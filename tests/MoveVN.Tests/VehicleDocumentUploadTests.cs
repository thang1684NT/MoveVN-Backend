using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Ai.DTOs;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Application.Modules.VehiclePricings.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class VehicleDocumentUploadTests
{
    [Fact]
    public async Task Accepted_document_is_stored_encrypted_and_returned_readable()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ENCRYPTION_KEY"] = "test-key",
            ["ENCRYPTION_WRITE_GCM"] = "true"
        }).Build();
        var encryption = new AesEncryptionService(configuration);
        await using var fixture = new Fixture("Pass", encryption);
        var response = await fixture.UploadAsync();
        var stored = Assert.Single(fixture.Context.VehicleDocuments.AsNoTracking());
        Assert.StartsWith("mvn2:", stored.FileUrl);
        Assert.StartsWith("mvn2:", stored.FilePublicId);
        Assert.Equal("https://example.com/cavet.png", encryption.Decrypt(stored.FileUrl));
        Assert.Equal("cloud-public-id", encryption.Decrypt(stored.FilePublicId));
        // The API returns an authenticated backend path, never the provider URL or public id.
        Assert.Equal($"/api/documents/vehicles/{stored.Id}", Assert.Single(response.Documents).FileUrl);
        Assert.DoesNotContain("example.com", Assert.Single(response.Documents).FileUrl);
    }

    [Theory]
    [InlineData("Pass", "Verified")]
    [InlineData("ManualReview", "ManualReview")]
    public async Task Complete_uses_preview_receipt_without_second_ai_call(string recommendation, string status)
    {
        await using var fixture = new Fixture(recommendation);
        var preview = await fixture.PreviewAsync();

        var response = await fixture.CompleteAsync(preview.VerificationId!);

        Assert.Equal(1, fixture.Ai.CallCount);
        Assert.Equal(1, fixture.Cloud.UploadCount);
        Assert.Equal(1, fixture.Receipts.ConsumeCount);
        Assert.Equal(status, Assert.Single(response.Documents).VerificationStatus);
        Assert.Equal(2, fixture.Context.Vehicles.Count());
        Assert.Equal(recommendation, Assert.Single(fixture.Logs.Entries).Recommendation);
        Assert.Equal(3, fixture.Notifications.Sent.Count);
        Assert.All(fixture.Notifications.Sent, n => Assert.Contains($"\"vehicleId\":{response.Id}", n.DataJson));
    }

    [Fact]
    public async Task Complete_rejects_swapped_file_without_using_receipt()
    {
        await using var fixture = new Fixture("Pass");
        var preview = await fixture.PreviewAsync();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.CompleteAsync(preview.VerificationId!, [4, 5, 6]));

        Assert.Equal("VEHICLE_9015", exception.ErrorCode.Code);
        Assert.Equal(0, fixture.Cloud.UploadCount);
        Assert.Equal(0, fixture.Receipts.ConsumeCount);
        Assert.Single(fixture.Context.Vehicles);
        Assert.Empty(fixture.Context.VehicleDocuments);
        Assert.Empty(fixture.Notifications.Sent);
    }

    [Fact]
    public async Task Complete_rejects_changed_vehicle_data_and_wrong_owner()
    {
        await using var fixture = new Fixture("Pass");
        var preview = await fixture.PreviewAsync();
        var request = Fixture.CreateRequest();
        request.LicensePlate = "59X1-99999";

        var changed = await Assert.ThrowsAsync<AppException>(() => fixture.CompleteAsync(preview.VerificationId!, request: request));
        var wrongOwner = await Assert.ThrowsAsync<AppException>(() => fixture.CompleteAsync(preview.VerificationId!, ownerId: 21));

        Assert.Equal("VEHICLE_9015", changed.ErrorCode.Code);
        Assert.Equal("VEHICLE_9015", wrongOwner.ErrorCode.Code);
        Assert.Equal(0, fixture.Cloud.UploadCount);
        Assert.Equal(0, fixture.Receipts.ConsumeCount);
        Assert.Single(fixture.Context.Vehicles);
    }

    [Fact]
    public async Task Complete_receipt_is_single_use()
    {
        await using var fixture = new Fixture("Pass");
        var preview = await fixture.PreviewAsync();
        await fixture.CompleteAsync(preview.VerificationId!);

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.CompleteAsync(preview.VerificationId!));

        Assert.Equal("VEHICLE_9015", exception.ErrorCode.Code);
        Assert.Equal(1, fixture.Cloud.UploadCount);
        Assert.Equal(1, fixture.Ai.CallCount);
        Assert.Equal(2, fixture.Context.Vehicles.Count());
    }

    [Fact]
    public async Task Complete_transaction_failure_cleans_up_cloud_file_without_creating_vehicle()
    {
        await using var fixture = new Fixture("Pass");
        var preview = await fixture.PreviewAsync();
        fixture.UnitOfWork.Failure = new InvalidOperationException("Database unavailable");

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.CompleteAsync(preview.VerificationId!));

        Assert.Equal(1, fixture.Cloud.UploadCount);
        Assert.Equal("cloud-public-id", Assert.Single(fixture.Cloud.DeletedPublicIds));
        Assert.Single(fixture.Context.Vehicles);
        Assert.Empty(fixture.Context.VehicleDocuments);
        Assert.Empty(fixture.Notifications.Sent);
    }

    [Fact]
    public async Task Preview_fails_closed_when_receipt_store_is_unavailable()
    {
        await using var fixture = new Fixture("Pass");
        fixture.Receipts.Failure = new HttpRequestException("Redis unavailable");

        var exception = await Assert.ThrowsAsync<AppException>(fixture.PreviewAsync);

        Assert.Equal("VEHICLE_9016", exception.ErrorCode.Code);
        Assert.Equal(0, fixture.Cloud.UploadCount);
    }

    [Theory]
    [InlineData("Pass", "Verified")]
    [InlineData("ManualReview", "ManualReview")]
    public async Task Accepted_result_uploads_file_after_ai_and_creates_document(string recommendation, string status)
    {
        await using var fixture = new Fixture(recommendation);

        var response = await fixture.UploadAsync();

        Assert.Equal(1, fixture.Cloud.UploadCount);
        Assert.Equal(1, fixture.Limiter.AcceptedCount);
        Assert.Equal(0, fixture.Limiter.FailureCount);
        var document = Assert.Single(fixture.Context.VehicleDocuments);
        Assert.Equal(status, document.VerificationStatus.ToString());
        Assert.Equal(recommendation == "Pass", document.Verified);
        Assert.True(document.IsCurrent);
        Assert.Equal("cloud-public-id", document.FilePublicId);
        Assert.Equal("https://example.com/cavet.png", document.FileUrl);
        Assert.Equal(status, Assert.Single(response.Documents).VerificationStatus);
        Assert.Equal(recommendation, Assert.Single(fixture.Logs.Entries).Recommendation);
    }

    [Theory]
    [InlineData("Reject")]
    [InlineData("NeedMoreInfo")]
    [InlineData("Failed")]
    public async Task Unaccepted_result_does_not_upload_or_create_a_document(string recommendation)
    {
        await using var fixture = new Fixture(recommendation);

        var exception = await Assert.ThrowsAsync<AppException>(fixture.UploadAsync);

        Assert.Equal("VEHICLE_9012", exception.ErrorCode.Code);
        Assert.Equal(0, fixture.Cloud.UploadCount);
        Assert.Empty(fixture.Context.VehicleDocuments);
        Assert.Equal("Pending", Assert.Single(fixture.Context.Vehicles).Status);
        Assert.Equal(recommendation is "Reject" or "NeedMoreInfo" ? 1 : 0, fixture.Limiter.FailureCount);
        Assert.Equal(recommendation, Assert.Single(fixture.Logs.Entries).Recommendation);
    }

    [Fact]
    public async Task Ai_failure_does_not_upload_or_create_a_document()
    {
        await using var fixture = new Fixture("Pass");
        fixture.Ai.Failure = new HttpRequestException("AI unavailable");

        var exception = await Assert.ThrowsAsync<AppException>(fixture.UploadAsync);

        Assert.Equal("VEHICLE_9013", exception.ErrorCode.Code);
        Assert.Equal(0, fixture.Cloud.UploadCount);
        Assert.Empty(fixture.Context.VehicleDocuments);
        Assert.Equal("AI unavailable", Assert.Single(fixture.Logs.Entries).ErrorMessage);
    }

    [Fact]
    public async Task Technical_ocr_failure_is_reported_without_penalizing_owner()
    {
        await using var fixture = new Fixture("NeedMoreInfo");
        fixture.Ai.Flags = ["OCR_PROCESSING_FAILED"];

        var preview = await fixture.Service.PreviewDocumentAsync(20,
            new MemoryStream([1, 2, 3]), "cavet.png", "Motorbike", 1, 2, "59X1-12345");
        var exception = await Assert.ThrowsAsync<AppException>(fixture.UploadAsync);

        Assert.Contains("OCR_PROCESSING_FAILED", preview.Flags);
        Assert.Equal("VEHICLE_9012", exception.ErrorCode.Code);
        Assert.Equal(0, fixture.Limiter.FailureCount);
        Assert.Equal(0, fixture.Cloud.UploadCount);
        Assert.Empty(fixture.Context.VehicleDocuments);
    }

    [Fact]
    public async Task Failed_replacement_keeps_previous_document_current()
    {
        await using var fixture = new Fixture("NeedMoreInfo");
        fixture.Context.VehicleDocuments.Add(new VehicleDocument
        {
            VehicleId = 10,
            DocType = "Registration",
            FileUrl = "https://example.com/old.png",
            IsCurrent = true,
            VerificationStatus = MoveVN.Domain.Enums.VehicleDocumentVerificationStatus.NeedMoreInfo
        });
        await fixture.Context.SaveChangesAsync();

        await Assert.ThrowsAsync<AppException>(fixture.UploadAsync);

        Assert.Equal(0, fixture.Cloud.UploadCount);
        var document = Assert.Single(fixture.Context.VehicleDocuments);
        Assert.True(document.IsCurrent);
        Assert.Equal("https://example.com/old.png", document.FileUrl);
    }

    [Fact]
    public async Task Verified_replacement_cleans_up_previous_failed_document()
    {
        await using var fixture = new Fixture("Pass");
        fixture.Context.VehicleDocuments.Add(new VehicleDocument
        {
            VehicleId = 10,
            DocType = "Registration",
            FileUrl = "https://example.com/old.png",
            FilePublicId = "old-public-id",
            IsCurrent = true,
            VerificationStatus = MoveVN.Domain.Enums.VehicleDocumentVerificationStatus.NeedMoreInfo
        });
        await fixture.Context.SaveChangesAsync();

        await fixture.UploadAsync();

        Assert.Equal("old-public-id", Assert.Single(fixture.Cloud.DeletedPublicIds));
        var oldDocument = fixture.Context.VehicleDocuments.Single(document => document.FilePublicId == "old-public-id");
        Assert.False(oldDocument.IsCurrent);
        Assert.NotNull(oldDocument.DeletedAt);
        Assert.Equal("Verified", fixture.Context.VehicleDocuments.Single(document => document.IsCurrent).VerificationStatus.ToString());
    }

    [Fact]
    public async Task Cloud_upload_failure_does_not_replace_current_document()
    {
        await using var fixture = new Fixture("Pass");
        fixture.Context.VehicleDocuments.Add(new VehicleDocument
        {
            VehicleId = 10,
            DocType = "Registration",
            FileUrl = "https://example.com/old.png",
            IsCurrent = true,
            VerificationStatus = MoveVN.Domain.Enums.VehicleDocumentVerificationStatus.NeedMoreInfo
        });
        await fixture.Context.SaveChangesAsync();
        fixture.Cloud.Failure = new HttpRequestException("Cloud unavailable");

        await Assert.ThrowsAsync<HttpRequestException>(fixture.UploadAsync);

        var document = Assert.Single(fixture.Context.VehicleDocuments);
        Assert.True(document.IsCurrent);
        Assert.Equal("https://example.com/old.png", document.FileUrl);
    }

    [Fact]
    public async Task Updating_customer_facing_fields_moves_approved_vehicle_back_to_pending()
    {
        await using var fixture = new Fixture("Pass");
        var vehicle = await fixture.Context.Vehicles.SingleAsync();
        vehicle.Status = VehicleStatus.Approved;
        vehicle.ApprovedAt = DateTime.UtcNow;
        vehicle.ApprovedBy = 99;
        await fixture.Context.SaveChangesAsync();

        var response = await fixture.Service.UpdateAsync(10, 20, Fixture.CreateUpdateRequest(description: "Mô tả mới"));

        Assert.Equal(VehicleStatus.Pending, response.Status);
        Assert.NotNull(vehicle.ApprovedAt);
        Assert.Equal(99, vehicle.ApprovedBy);
    }

    [Fact]
    public async Task Updating_operational_fields_keeps_approved_vehicle_approved()
    {
        await using var fixture = new Fixture("Pass");
        var vehicle = await fixture.Context.Vehicles.SingleAsync();
        vehicle.Status = VehicleStatus.Approved;
        await fixture.Context.SaveChangesAsync();

        var request = Fixture.CreateUpdateRequest();
        request.DepositPercent = 30;
        request.SecurityRequiresDeposit = true;
        request.SecurityDepositAmount = 2_000_000;
        var response = await fixture.Service.UpdateAsync(10, 20, request);

        Assert.Equal(VehicleStatus.Approved, response.Status);
        Assert.Equal(30, response.DepositPercent);
    }

    [Fact]
    public async Task Updating_images_replaces_them_and_moves_approved_vehicle_back_to_pending()
    {
        await using var fixture = new Fixture("Pass");
        var vehicle = await fixture.Context.Vehicles.SingleAsync();
        vehicle.Status = VehicleStatus.Approved;
        vehicle.ApprovedAt = DateTime.UtcNow;
        vehicle.ApprovedBy = 99;
        fixture.Context.VehicleImages.AddRange(
            new VehicleImage { VehicleId = 10, ImageUrl = "https://example.com/old-1.jpg", IsPrimary = true, SortOrder = 0 },
            new VehicleImage { VehicleId = 10, ImageUrl = "https://example.com/old-2.jpg", SortOrder = 1 });
        await fixture.Context.SaveChangesAsync();
        var request = Fixture.CreateUpdateRequest();
        request.ImageUrls = ["https://example.com/new-1.jpg", "https://example.com/new-2.jpg"];
        request.FeaturedImageIndex = 1;

        var response = await fixture.Service.UpdateAsync(10, 20, request);

        Assert.Equal(VehicleStatus.Pending, response.Status);
        Assert.NotNull(vehicle.ApprovedAt);
        Assert.Equal(99, vehicle.ApprovedBy);
        var images = await fixture.Context.VehicleImages.OrderBy(image => image.SortOrder).ToListAsync();
        Assert.Collection(images,
            image =>
            {
                Assert.Equal("https://example.com/new-1.jpg", image.ImageUrl);
                Assert.False(image.IsPrimary);
            },
            image =>
            {
                Assert.Equal("https://example.com/new-2.jpg", image.ImageUrl);
                Assert.True(image.IsPrimary);
            });
    }

    [Fact]
    public async Task Omitting_images_from_update_keeps_existing_images()
    {
        await using var fixture = new Fixture("Pass");
        var vehicle = await fixture.Context.Vehicles.SingleAsync();
        vehicle.Status = VehicleStatus.Approved;
        fixture.Context.VehicleImages.Add(new VehicleImage
        {
            VehicleId = 10,
            ImageUrl = "https://example.com/current.jpg",
            IsPrimary = true,
            SortOrder = 0
        });
        await fixture.Context.SaveChangesAsync();

        var response = await fixture.Service.UpdateAsync(10, 20, Fixture.CreateUpdateRequest());

        Assert.Equal(VehicleStatus.Approved, response.Status);
        var image = await fixture.Context.VehicleImages.SingleAsync();
        Assert.Equal("https://example.com/current.jpg", image.ImageUrl);
        Assert.True(image.IsPrimary);
    }

    [Fact]
    public async Task Owner_cannot_change_vehicle_license_plate()
    {
        await using var fixture = new Fixture("Pass");
        var request = Fixture.CreateUpdateRequest();
        request.LicensePlate = "59X1-99999";

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.UpdateAsync(10, 20, request));

        Assert.Equal("VEHICLE_9017", exception.ErrorCode.Code);
        Assert.Equal("59X1-11111", (await fixture.Context.Vehicles.SingleAsync()).LicensePlate);
    }

    [Fact]
    public async Task Owner_cannot_replace_verified_vehicle_document()
    {
        await using var fixture = new Fixture("Pass");
        fixture.Context.VehicleDocuments.Add(new VehicleDocument
        {
            VehicleId = 10,
            DocType = "Registration",
            FileUrl = "https://example.com/verified.png",
            IsCurrent = true,
            Verified = true,
            VerificationStatus = MoveVN.Domain.Enums.VehicleDocumentVerificationStatus.Verified
        });
        await fixture.Context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<AppException>(fixture.UploadAsync);

        Assert.Equal("VEHICLE_9018", exception.ErrorCode.Code);
        Assert.Equal(0, fixture.Ai.CallCount);
        Assert.Equal(0, fixture.Cloud.UploadCount);
    }

    [Fact]
    public async Task Create_vehicle_rejects_legacy_document_url()
    {
        await using var fixture = new Fixture("Pass");

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(20,
            new CreateVehicleRequest { DocumentFileUrl = "https://example.com/cavet.png" }));

        Assert.Equal("VEHICLE_9014", exception.ErrorCode.Code);
        Assert.Equal(0, fixture.Cloud.UploadCount);
        Assert.Single(fixture.Context.Vehicles);
    }

    [Fact]
    public async Task Description_suggestion_resolves_catalog_data_before_calling_ai()
    {
        await using var fixture = new Fixture("Pass");
        fixture.Context.VehicleModelVariant.Add(new VehicleModelVariant
        {
            Id = 3,
            ModelId = 2,
            Name = "ABS",
            VehicleType = "Motorbike",
            BikeType = "Sport",
            EngineCapacity = "150cc"
        });
        fixture.Context.VehicleFeature.Add(new VehicleFeature
        {
            Id = 4,
            Name = "Phanh ABS",
            VehicleType = "Motorbike"
        });
        fixture.Context.Area.Add(new Area
        {
            Id = 5,
            Province = "TP.HCM",
            District = "Quận 7",
            PricingRegionId = 1
        });
        await fixture.Context.SaveChangesAsync();

        var result = await fixture.Service.GenerateDescriptionSuggestionAsync(
            new VehicleDescriptionSuggestionRequest
            {
                BrandId = 1,
                ModelId = 2,
                VariantId = 3,
                VehicleType = "Motorbike",
                Year = 2025,
                OdometerKm = 5_000,
                Address = "504 Nguyễn Văn Linh",
                AreaId = 5,
                FeatureIds = [4],
                ExistingDescription = "Mô tả cũ"
            });

        Assert.Equal("Mô tả xe do AI gợi ý.", result.Description);
        var aiRequest = Assert.IsType<AiVehicleDescriptionSuggestionRequest>(fixture.DescriptionAi.LastRequest);
        Assert.Equal("Honda", aiRequest.BrandName);
        Assert.Equal("Winner X", aiRequest.ModelName);
        Assert.Equal("ABS", aiRequest.VariantName);
        Assert.Equal("Sport", aiRequest.BikeType);
        Assert.Equal("150cc", aiRequest.EngineCapacity);
        Assert.Equal(["Phanh ABS"], aiRequest.Features);
        Assert.Equal("TP.HCM - Quận 7", aiRequest.AreaName);
        Assert.Equal("Mô tả cũ", aiRequest.ExistingDescription);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public VehicleSubmissionNotifications Notifications { get; } = new();
        public AppDbContext Context { get; }
        public FakeCloudinary Cloud { get; } = new();
        public FakeAi Ai { get; }
        public FakeLogs Logs { get; } = new();
        public FakeLimiter Limiter { get; } = new();
        public FakeReceiptStore Receipts { get; } = new();
        public FakeDescriptionAiClient DescriptionAi { get; } = new();
        public FakeUnitOfWork UnitOfWork { get; }
        public VehicleService Service { get; }

        public Fixture(string recommendation, IEncryptionService? encryption = null)
        {
            Context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            Context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Honda", VehicleType = "Motorbike" });
            Context.VehicleModel.Add(new VehicleModel { Id = 2, BrandId = 1, Name = "Winner X" });
            Context.Vehicles.Add(new Vehicle
            {
                Id = 10,
                OwnerId = 20,
                BrandId = 1,
                ModelId = 2,
                VehicleType = "Motorbike",
                Year = 2025,
                LicensePlate = "59X1-11111",
                Address = "Test address",
                Status = VehicleStatus.Pending
            });
            Context.SaveChanges();
            VehicleSubmissionTestData.SeedRecipients(Context);

            Ai = new FakeAi(recommendation, Cloud);
            UnitOfWork = new FakeUnitOfWork(Context);
            Service = new VehicleService(new VehicleCatalogRepository(Context), new FakePricing(), Cloud, Ai,
                Logs, Limiter, null!, Receipts, UnitOfWork, DescriptionAi, null!, encryption: encryption,
                notifications: Notifications, users: new UserRepository(Context, null!));
        }

        public static CreateVehicleRequest CreateRequest() => new()
        {
            BrandId = 1,
            ModelId = 2,
            VehicleType = "Motorbike",
            LicensePlate = "59X1-12345",
            Year = 2025,
            DepositPercent = 20,
            PricingMode = "Fixed",
            PricePerDay = 100_000,
            FixedPricePerDay = 100_000,
            Address = "Test address"
        };

        public static UpdateVehicleRequest CreateUpdateRequest(string? description = null) => new()
        {
            Year = 2025,
            LicensePlate = "59X1-11111",
            Description = description,
            Address = "Test address",
            DepositPercent = 20,
            SecurityRequiresDeposit = false,
            SecurityDepositAmount = 0,
            FeatureIds = [],
            SurchargePolicies = []
        };

        public Task<VehicleDocumentPreviewResponse> PreviewAsync()
            => Service.PreviewDocumentAsync(20, new MemoryStream([1, 2, 3]), "cavet.png", "Motorbike", 1, 2, "59X1-12345");

        public Task<VehicleDetailResponse> CompleteAsync(string verificationId, byte[]? file = null, CreateVehicleRequest? request = null, long ownerId = 20)
            => Service.CreateVerifiedAsync(ownerId, request ?? CreateRequest(), new MemoryStream(file ?? [1, 2, 3]), "cavet.png", verificationId);

        public Task<VehicleDetailResponse> UploadAsync()
            => Service.UploadDocumentAsync(10, 20, new MemoryStream([1, 2, 3]), "cavet.png");

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private sealed class FakeAi(string recommendation, FakeCloudinary cloud) : IVehicleRegistrationVerificationService
    {
        public Exception? Failure { get; set; }
        public List<string> Flags { get; set; } = [];
        public int CallCount { get; private set; }

        public Task<VehicleRegistrationVerificationResult> VerifyAsync(VehicleRegistrationVerificationRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public async Task<VehicleRegistrationVerificationResult> VerifyFileAsync(VehicleRegistrationVerificationRequest request,
            Stream fileStream, string fileName, CancellationToken cancellationToken = default)
        {
            CallCount++;
            Assert.Equal(0, cloud.UploadCount);
            Assert.Equal("Motorbike", request.ExpectedVehicleType);
            Assert.Equal("Honda", request.ExpectedBrand);
            Assert.Equal("Winner X", request.ExpectedModel);
            Assert.False(string.IsNullOrWhiteSpace(request.ExpectedLicensePlate));
            Assert.Equal(new byte[] { 1, 2, 3 }, await ReadAllAsync(fileStream, cancellationToken));
            if (Failure is not null)
                throw Failure;
            return new VehicleRegistrationVerificationResult
            {
                Recommendation = recommendation,
                Valid = recommendation == "Pass",
                Message = "AI decision",
                Flags = Flags,
                Extracted = new VehicleRegistrationExtractedResult { LicensePlate = "59X1-12345" }
            };
        }
    }

    private sealed class FakeDescriptionAiClient : IAiVehicleSearchClient
    {
        public AiVehicleDescriptionSuggestionRequest? LastRequest { get; private set; }

        public Task<AiVehicleDescriptionSuggestionResponse> GenerateVehicleDescriptionAsync(
            AiVehicleDescriptionSuggestionRequest request,
            CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            return Task.FromResult(new AiVehicleDescriptionSuggestionResponse
            {
                Description = "Mô tả xe do AI gợi ý."
            });
        }

        public Task<AiParsedVehicleQuery> ParseVehicleQueryAsync(string query, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<AiVehicleSearchResponse> SearchVehiclesAsync(AiVehicleSearchRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<AiModelTestResponse> TestModelAsync(AiModelTestRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<AiVehicleReindexResponse> ReindexVehicleAsync(long vehicleId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<AiVehicleBatchReindexResponse> ReindexVehiclesAsync(AiVehicleBatchReindexRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<AiHealthResponse> GetHealthAsync(CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }

    private sealed class FakeReceiptStore : IVehicleDocumentVerificationReceiptStore
    {
        private readonly Dictionary<string, VehicleDocumentVerificationReceipt> _receipts = [];
        public Exception? Failure { get; set; }
        public int ConsumeCount { get; private set; }

        public Task<string> CreateAsync(VehicleDocumentVerificationReceipt receipt, CancellationToken cancellationToken = default)
        {
            if (Failure is not null) throw Failure;
            var id = Guid.NewGuid().ToString("N");
            receipt.ExpiresAt = DateTime.UtcNow.AddMinutes(10);
            _receipts[id] = receipt;
            return Task.FromResult(id);
        }

        public Task<VehicleDocumentVerificationReceipt?> GetAsync(string verificationId, CancellationToken cancellationToken = default)
        {
            if (Failure is not null) throw Failure;
            return Task.FromResult(_receipts.GetValueOrDefault(verificationId));
        }

        public Task<VehicleDocumentVerificationReceipt?> ConsumeAsync(string verificationId, CancellationToken cancellationToken = default)
        {
            ConsumeCount++;
            var receipt = _receipts.GetValueOrDefault(verificationId);
            _receipts.Remove(verificationId);
            return Task.FromResult(receipt);
        }
    }

    private sealed class FakeUnitOfWork(AppDbContext context) : IUnitOfWork
    {
        public Exception? Failure { get; set; }
        public void Dispose() { }
        public IGenericRepository<T> Repository<T>() where T : MoveVN.Domain.Common.BaseEntity => throw new NotImplementedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => context.SaveChangesAsync(cancellationToken);
        public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
        {
            if (Failure is not null) throw Failure;
            await operation(cancellationToken);
        }
    }

    private sealed class FakePricing : IPricingCalculatorService
    {
        public Task<PricingSuggestionResponse> GetSuggestionAsync(int modelId, int areaId, DateOnly? date = null, decimal? vacantRate = null, CancellationToken cancellationToken = default, bool includeDynamic = false)
            => throw new NotImplementedException();
        public Task ValidatePricingAsync(Vehicle vehicle, UpdateVehiclePricingRequest request, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        public Task<decimal> CalculateCurrentPriceAsync(Vehicle vehicle, UpdateVehiclePricingRequest request, DateOnly date, CancellationToken cancellationToken = default)
            => Task.FromResult(request.FixedPricePerDay ?? 100_000m);
    }

    private sealed class FakeCloudinary : ICloudinaryService
    {
        public int UploadCount { get; private set; }
        public Exception? Failure { get; set; }
        public List<string> DeletedPublicIds { get; } = [];

        public async Task<CloudinaryUploadResult> UploadAsync(Stream fileStream, string fileName, string folder, CancellationToken cancellationToken = default)
        {
            Assert.Equal(new byte[] { 1, 2, 3 }, await ReadAllAsync(fileStream, cancellationToken));
            UploadCount++;
            if (Failure is not null)
                throw Failure;
            return new CloudinaryUploadResult("cloud-public-id", "https://example.com/cavet.png", 100, 100, 3);
        }

        public Task<CloudinaryUploadResult> UploadWithPublicIdAsync(Stream fileStream, string fileName, string publicId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<string> GetSignedUrlAsync(string publicId, int expiryMinutes = 60)
            => throw new NotImplementedException();

        public Task DeleteAsync(string publicId, CancellationToken cancellationToken = default)
        {
            DeletedPublicIds.Add(publicId);
            return Task.CompletedTask;
        }

        public Task<bool> TryDeleteDocumentAsync(string? publicId, string? reference, CancellationToken cancellationToken = default)
        {
            if (!string.IsNullOrEmpty(publicId)) DeletedPublicIds.Add(publicId);
            return Task.FromResult(true);
        }
    }

    private sealed class FakeLogs : IVehicleVerificationLogService
    {
        public List<VehicleVerificationLogEntry> Entries { get; } = [];

        public Task LogAsync(VehicleVerificationLogEntry entry, CancellationToken cancellationToken = default)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeLimiter : IVehicleDocumentUploadAttemptLimiter
    {
        public int FailureCount { get; private set; }
        public int AcceptedCount { get; private set; }

        public Task<VehicleDocumentUploadAttemptState> GetStateAsync(long ownerId, CancellationToken cancellationToken = default)
            => Task.FromResult(new VehicleDocumentUploadAttemptState());

        public Task RegisterFailureAsync(long ownerId, CancellationToken cancellationToken = default)
        {
            FailureCount++;
            return Task.CompletedTask;
        }

        public Task RegisterAcceptedAsync(long ownerId, CancellationToken cancellationToken = default)
        {
            AcceptedCount++;
            return Task.CompletedTask;
        }
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }
}
