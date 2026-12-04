using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Documents.Interfaces;
using MoveVN.Application.Modules.Documents.Services;
using MoveVN.Application.Modules.DriverLicenses.DTOs;
using MoveVN.Application.Modules.Owner.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class DocumentImageAccessTests
{
    private const long OwnerId = 501;
    private const long StrangerId = 502;
    private const long StaffId = 503;
    private const long VerificationId = 9001;
    private const long VehicleId = 7001;
    private const long VehicleDocumentId = 8001;

    private sealed class FakeUserContext : ICurrentUserContext
    {
        public long? UserId { get; set; }
    }

    private sealed class RecordingStorage : IDocumentImageStorage
    {
        public string? LastPublicId { get; private set; }
        public string? LastUrl { get; private set; }
        public bool Fail { get; set; }

        public Task<DocumentImageContent> LoadAsync(string? publicId, string? url, CancellationToken cancellationToken = default)
        {
            LastPublicId = publicId;
            LastUrl = url;
            if (Fail) throw new InvalidOperationException("provider failure");
            return Task.FromResult(new DocumentImageContent([1, 2, 3], "image/jpeg"));
        }
    }

    private sealed class Fixture
    {
        public required AppDbContext Context { get; init; }
        public required AesEncryptionService Encryption { get; init; }
        public required RecordingStorage Storage { get; init; }
        public required FakeUserContext CurrentUser { get; init; }
        public required DocumentAccessService Service { get; init; }
    }

    private static AesEncryptionService Encryption(bool writeGcm = true) => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ENCRYPTION_KEY"] = "document-image-test-secret",
            ["ENCRYPTION_WRITE_GCM"] = writeGcm ? "true" : "false"
        }).Build());

    private static async Task<Fixture> CreateAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var context = new AppDbContext(options);
        var encryption = Encryption();
        var storage = new RecordingStorage();
        var currentUser = new FakeUserContext { UserId = OwnerId };

        context.Users.AddRange(
            new User { Id = OwnerId, Email = "owner@example.com", FullName = "Chủ xe", Status = "Active" },
            new User { Id = StrangerId, Email = "stranger@example.com", FullName = "Người khác", Status = "Active" },
            new User { Id = StaffId, Email = "staff@example.com", FullName = "Nhân viên", Status = "Active" });
        context.Roles.AddRange(
            new Role { Id = 1, Name = "Customer" },
            new Role { Id = 2, Name = "Staff" });
        context.UserRoles.AddRange(
            new UserRole { UserId = OwnerId, RoleId = 1, AssignedAt = DateTime.UtcNow },
            new UserRole { UserId = StrangerId, RoleId = 1, AssignedAt = DateTime.UtcNow },
            new UserRole { UserId = StaffId, RoleId = 2, AssignedAt = DateTime.UtcNow });
        context.VerificationRequests.Add(new VerificationRequest
        {
            Id = VerificationId,
            UserId = OwnerId,
            Type = "NationalId",
            Status = "Verified",
            FrontImagePublicId = encryption.Encrypt("movevn/private/identity/501/front")!,
            FrontImageUrl = encryption.Encrypt("https://res.cloudinary.com/movevn/image/upload/v1/front.jpg"),
            BackImageUrl = "https://res.cloudinary.com/movevn/image/upload/v1/back.jpg",
            CreatedAt = DateTime.UtcNow
        });
        context.Vehicles.Add(new Vehicle
        {
            Id = VehicleId,
            OwnerId = OwnerId,
            BrandId = 1,
            ModelId = 1,
            VehicleType = "Motorbike",
            Year = 2024,
            LicensePlate = "59A-12345",
            Address = "Hà Nội",
            PricePerDay = 100_000m,
            Status = "Approved"
        });
        context.VehicleDocuments.Add(new VehicleDocument
        {
            Id = VehicleDocumentId,
            VehicleId = VehicleId,
            DocType = "Registration",
            FilePublicId = encryption.Encrypt("movevn/private/vehicles/501/registration")!,
            IsCurrent = true
        });
        await context.SaveChangesAsync();

        var service = new DocumentAccessService(
            currentUser,
            new UserRepository(context, encryption),
            new VehicleCatalogRepository(context),
            new RoleRepository(context),
            encryption,
            storage,
            NullLogger<DocumentAccessService>.Instance);

        return new Fixture
        {
            Context = context,
            Encryption = encryption,
            Storage = storage,
            CurrentUser = currentUser,
            Service = service
        };
    }

    [Fact]
    public async Task Owner_ReadsOwnVerificationImage_AndProviderReferenceStaysServerSide()
    {
        var fixture = await CreateAsync();

        var image = await fixture.Service.GetVerificationImageAsync(VerificationId, "front");

        image.ContentType.Should().Be("image/jpeg");
        fixture.Storage.LastPublicId.Should().Be("movevn/private/identity/501/front");
        fixture.Storage.LastUrl.Should().StartWith("https://res.cloudinary.com/movevn/image/upload/");
    }

    [Fact]
    public async Task LegacyUrlOnlyRows_AreServedThroughTheBackend()
    {
        var fixture = await CreateAsync();

        await fixture.Service.GetVerificationImageAsync(VerificationId, "back");

        fixture.Storage.LastPublicId.Should().BeNull();
        fixture.Storage.LastUrl.Should().Be("https://res.cloudinary.com/movevn/image/upload/v1/back.jpg");
    }

    [Fact]
    public async Task PlaintextLegacyReferences_AreServed()
    {
        var encryption = Encryption(writeGcm: false);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var context = new AppDbContext(options);
        context.Users.Add(new User { Id = OwnerId, Email = "owner@example.com", FullName = "Chủ xe", Status = "Active" });
        context.VerificationRequests.Add(new VerificationRequest
        {
            Id = VerificationId,
            UserId = OwnerId,
            Type = "NationalId",
            Status = "Verified",
            FrontImagePublicId = "movevn/private/identity/501/front",
            CreatedAt = DateTime.UtcNow
        });
        await context.SaveChangesAsync();

        var storage = new RecordingStorage();
        var service = new DocumentAccessService(
            new FakeUserContext { UserId = OwnerId },
            new UserRepository(context, encryption),
            new VehicleCatalogRepository(context),
            new RoleRepository(context),
            encryption,
            storage,
            NullLogger<DocumentAccessService>.Instance);

        await service.GetVerificationImageAsync(VerificationId, "front");

        storage.LastPublicId.Should().Be("movevn/private/identity/501/front");
    }

    [Fact]
    public async Task OtherCustomers_CannotReadSomeoneElsesDocument()
    {
        var fixture = await CreateAsync();
        fixture.CurrentUser.UserId = StrangerId;

        var act = () => fixture.Service.GetVerificationImageAsync(VerificationId, "front");

        (await act.Should().ThrowAsync<AppException>()).Which.ErrorCode.Should().Be(ErrorCode.FORBIDDEN);
        fixture.Storage.LastPublicId.Should().BeNull();
    }

    [Fact]
    public async Task AnonymousRequests_AreRejected()
    {
        var fixture = await CreateAsync();
        fixture.CurrentUser.UserId = null;

        var act = () => fixture.Service.GetVerificationImageAsync(VerificationId, "front");

        await act.Should().ThrowAsync<AppException>();
        fixture.Storage.LastPublicId.Should().BeNull();
    }

    [Fact]
    public async Task Staff_CanReadAnyVerificationAndVehicleDocument()
    {
        var fixture = await CreateAsync();
        fixture.CurrentUser.UserId = StaffId;

        await fixture.Service.GetVerificationImageAsync(VerificationId, "front");
        fixture.Storage.LastPublicId.Should().Be("movevn/private/identity/501/front");

        await fixture.Service.GetVehicleDocumentImageAsync(VehicleDocumentId);
        fixture.Storage.LastPublicId.Should().Be("movevn/private/vehicles/501/registration");
    }

    [Fact]
    public async Task VehicleDocument_IsScopedToItsOwner()
    {
        var fixture = await CreateAsync();

        await fixture.Service.GetVehicleDocumentImageAsync(VehicleDocumentId);
        fixture.Storage.LastPublicId.Should().Be("movevn/private/vehicles/501/registration");

        fixture.CurrentUser.UserId = StrangerId;
        var act = () => fixture.Service.GetVehicleDocumentImageAsync(VehicleDocumentId);
        (await act.Should().ThrowAsync<AppException>()).Which.ErrorCode.Should().Be(ErrorCode.FORBIDDEN);
    }

    [Fact]
    public async Task UnknownSideAndMissingReference_ReturnNotFound()
    {
        var fixture = await CreateAsync();

        var unknownSide = () => fixture.Service.GetVerificationImageAsync(VerificationId, "passport");
        await unknownSide.Should().ThrowAsync<AppException>();

        var selfie = () => fixture.Service.GetVerificationImageAsync(VerificationId, "selfie");
        (await selfie.Should().ThrowAsync<AppException>()).Which.ErrorCode.Should().Be(ErrorCode.NOT_FOUND);
    }

    [Fact]
    public async Task ProviderFailure_IsReportedAsNotFoundWithoutDetail()
    {
        var fixture = await CreateAsync();
        fixture.Storage.Fail = true;

        var act = () => fixture.Service.GetVerificationImageAsync(VerificationId, "front");

        var error = (await act.Should().ThrowAsync<AppException>()).Which;
        error.ErrorCode.Should().Be(ErrorCode.NOT_FOUND);
        error.Message.Should().NotContain("provider failure");
    }

    [Fact]
    public async Task NationalIdDetailResponse_ReturnsBackendPathInsteadOfProviderUrl()
    {
        var fixture = await CreateAsync();
        var repository = new UserRepository(fixture.Context, fixture.Encryption);

        var detail = await repository.GetNationalIdVerificationDetailAsync(VerificationId);

        detail.Should().NotBeNull();
        detail!.FrontImageUrl.Should().Be($"/api/documents/verifications/{VerificationId}/front");
        detail.FrontImageUrl.Should().NotContain("res.cloudinary.com");
    }

    [Fact]
    public async Task DriverLicenseDetailResponse_ReturnsBackendPathInsteadOfProviderUrl()
    {
        var fixture = await CreateAsync();
        var request = new VerificationRequest
        {
            Id = 9100,
            UserId = OwnerId,
            Type = "DriverLicense",
            Status = "Verified",
            FrontImagePublicId = fixture.Encryption.Encrypt("movevn/private/gplx/501/front")!,
            FrontImageUrl = fixture.Encryption.Encrypt("https://res.cloudinary.com/movevn/image/upload/v1/gplx.jpg"),
            ExternalResultJson = "{\"extracted\":{\"licenseClass\":\"A1\"}}",
            CreatedAt = DateTime.UtcNow
        };
        fixture.Context.VerificationRequests.Add(request);
        await fixture.Context.SaveChangesAsync();

        var repository = new DriverLicenseVerificationRepository(fixture.Context, fixture.Encryption);
        var detail = await repository.GetDetailAsync(request.Id);

        detail.Should().NotBeNull();
        detail!.FrontImageUrl.Should().Be($"/api/documents/verifications/{request.Id}/front");
        detail.FrontImageUrl.Should().NotContain("res.cloudinary.com");
    }

    private sealed class StubAccessService(DocumentImageContent content) : IDocumentAccessService
    {
        public Task<DocumentImageContent> GetVerificationImageAsync(long verificationRequestId, string side, CancellationToken cancellationToken = default)
            => Task.FromResult(content);

        public Task<DocumentImageContent> GetVehicleDocumentImageAsync(long vehicleDocumentId, CancellationToken cancellationToken = default)
            => Task.FromResult(content);
    }

    [Fact]
    public async Task Controller_StreamsImageWithNoStoreAndNoRedirect()
    {
        var controller = new MoveVN.Api.Controllers.DocumentsController(
            new StubAccessService(new DocumentImageContent([1, 2, 3], "image/jpeg")))
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext()
            }
        };

        var result = await controller.GetVerificationImage(VerificationId, "front");

        var file = Assert.IsType<Microsoft.AspNetCore.Mvc.FileContentResult>(result);
        Assert.Equal("image/jpeg", file.ContentType);
        Assert.Equal([1, 2, 3], file.FileContents);
        Assert.Equal("private, no-store", controller.Response.Headers.CacheControl.ToString());
        Assert.False(controller.Response.Headers.ContainsKey("Location"));
    }

    [Fact]
    public void DocumentImageLinks_AreRelativeAndCarryNoSecrets()
    {
        MoveVN.Application.Common.Security.DocumentImageLink.Verification(12, "front")
            .Should().Be("/api/documents/verifications/12/front");
        MoveVN.Application.Common.Security.DocumentImageLink.Vehicle(34)
            .Should().Be("/api/documents/vehicles/34");
    }
}
