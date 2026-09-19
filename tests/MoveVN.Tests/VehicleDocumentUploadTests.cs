using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class VehicleDocumentUploadTests
{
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
    public async Task Create_vehicle_rejects_legacy_document_url()
    {
        await using var fixture = new Fixture("Pass");

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(20,
            new CreateVehicleRequest { DocumentFileUrl = "https://example.com/cavet.png" }));

        Assert.Equal("VEHICLE_9014", exception.ErrorCode.Code);
        Assert.Equal(0, fixture.Cloud.UploadCount);
        Assert.Single(fixture.Context.Vehicles);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public AppDbContext Context { get; }
        public FakeCloudinary Cloud { get; } = new();
        public FakeAi Ai { get; }
        public FakeLogs Logs { get; } = new();
        public FakeLimiter Limiter { get; } = new();
        public VehicleService Service { get; }

        public Fixture(string recommendation)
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
                LicensePlate = "59X1-12345",
                Status = VehicleStatus.Pending
            });
            Context.SaveChanges();

            Ai = new FakeAi(recommendation, Cloud);
            Service = new VehicleService(new VehicleCatalogRepository(Context), null!, Cloud, Ai,
                Logs, Limiter, null!);
        }

        public Task<VehicleResponse> UploadAsync()
            => Service.UploadDocumentAsync(10, 20, new MemoryStream([1, 2, 3]), "cavet.png");

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private sealed class FakeAi(string recommendation, FakeCloudinary cloud) : IVehicleRegistrationVerificationService
    {
        public Exception? Failure { get; set; }

        public Task<VehicleRegistrationVerificationResult> VerifyAsync(VehicleRegistrationVerificationRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public async Task<VehicleRegistrationVerificationResult> VerifyFileAsync(VehicleRegistrationVerificationRequest request,
            Stream fileStream, string fileName, CancellationToken cancellationToken = default)
        {
            Assert.Equal(0, cloud.UploadCount);
            Assert.Equal("Motorbike", request.ExpectedVehicleType);
            Assert.Equal("Honda", request.ExpectedBrand);
            Assert.Equal("Winner X", request.ExpectedModel);
            Assert.Equal("59X1-12345", request.ExpectedLicensePlate);
            Assert.Equal(new byte[] { 1, 2, 3 }, await ReadAllAsync(fileStream, cancellationToken));
            if (Failure is not null)
                throw Failure;
            return new VehicleRegistrationVerificationResult
            {
                Recommendation = recommendation,
                Valid = recommendation == "Pass",
                Message = "AI decision",
                Extracted = new VehicleRegistrationExtractedResult { LicensePlate = "59X1-12345" }
            };
        }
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
