using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Users.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

public class PublicUserProfileServiceTests
{
    private const long UserId = 100;

    [Fact]
    public async Task Customer_only_is_not_reported_as_public_owner()
    {
        await using var context = CreateContext();
        SeedUser(context, UserId, status: "Active");
        await context.SaveChangesAsync();

        var profile = await CreateService(context).GetProfileAsync(UserId);

        profile.IsOwner.Should().BeFalse();
        profile.IsVerified.Should().BeFalse();
        profile.Vehicles.Should().BeEmpty();
        profile.TotalVehicles.Should().Be(0);
        profile.CompletedTripsAsOwner.Should().Be(0);
    }

    [Fact]
    public async Task Owner_pending_approval_is_not_public_owner_and_hides_vehicles()
    {
        await using var context = CreateContext();
        SeedUser(context, UserId, status: "Active");
        context.OwnerProfiles.Add(new OwnerProfile { UserId = UserId, IsVerified = false });
        SeedVehicle(context, id: 1, ownerId: UserId, status: VehicleStatus.Approved);
        await context.SaveChangesAsync();

        var profile = await CreateService(context).GetProfileAsync(UserId);

        profile.IsOwner.Should().BeFalse();
        profile.IsVerified.Should().BeFalse();
        profile.Vehicles.Should().BeEmpty();
    }

    [Fact]
    public async Task Approved_owner_exposes_only_approved_vehicles()
    {
        await using var context = CreateContext();
        SeedUser(context, UserId, status: "Active");
        context.OwnerProfiles.Add(new OwnerProfile { UserId = UserId, IsVerified = true });
        SeedVehicle(context, id: 1, ownerId: UserId, status: VehicleStatus.Approved);
        SeedVehicle(context, id: 2, ownerId: UserId, status: VehicleStatus.Pending);
        SeedVehicle(context, id: 3, ownerId: UserId, status: VehicleStatus.Rejected);
        await context.SaveChangesAsync();

        var profile = await CreateService(context).GetProfileAsync(UserId);

        profile.IsOwner.Should().BeTrue();
        profile.IsVerified.Should().BeTrue();
        profile.Vehicles.Should().ContainSingle(v => v.Id == 1);
        profile.TotalVehicles.Should().Be(1);
    }

    [Fact]
    public async Task Suspended_owner_is_not_presented_publicly()
    {
        await using var context = CreateContext();
        SeedUser(context, UserId, status: "Suspended");
        context.OwnerProfiles.Add(new OwnerProfile { UserId = UserId, IsVerified = true });
        SeedVehicle(context, id: 1, ownerId: UserId, status: VehicleStatus.Approved);
        await context.SaveChangesAsync();

        var profile = await CreateService(context).GetProfileAsync(UserId);

        profile.IsOwner.Should().BeFalse();
        profile.Vehicles.Should().BeEmpty();
    }

    [Fact]
    public async Task Deleted_user_is_treated_as_not_found()
    {
        await using var context = CreateContext();
        SeedUser(context, UserId, status: "Deleted");
        await context.SaveChangesAsync();

        var act = () => CreateService(context).GetProfileAsync(UserId);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Missing_user_is_treated_as_not_found()
    {
        await using var context = CreateContext();

        var act = () => CreateService(context).GetProfileAsync(999);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Completed_trips_are_split_by_role_and_only_count_completed()
    {
        await using var context = CreateContext();
        SeedUser(context, UserId, status: "Active");
        context.OwnerProfiles.Add(new OwnerProfile { UserId = UserId, IsVerified = true });
        context.Bookings.AddRange(
            NewBooking(1, customerId: 50, ownerId: UserId, status: "Completed"),
            NewBooking(2, customerId: 51, ownerId: UserId, status: "Completed"),
            NewBooking(3, customerId: 52, ownerId: UserId, status: "Cancelled"),
            NewBooking(4, customerId: UserId, ownerId: 60, status: "Completed"),
            NewBooking(5, customerId: UserId, ownerId: 61, status: "InProgress"));
        await context.SaveChangesAsync();

        var profile = await CreateService(context).GetProfileAsync(UserId);

        profile.CompletedTripsAsOwner.Should().Be(2);
        profile.CompletedTripsAsCustomer.Should().Be(1);
    }

    [Fact]
    public async Task Review_total_is_not_capped_at_recent_list_and_private_reviews_are_excluded()
    {
        await using var context = CreateContext();
        SeedUser(context, UserId, status: "Active");
        for (var i = 1; i <= 25; i++)
        {
            context.Reviews.Add(NewReview(i, bookingId: i, reviewerId: 500 + i, revieweeId: UserId, rating: 5, isPublic: true, createdAt: DateTime.UtcNow.AddMinutes(-i)));
        }
        // Private review must not be counted nor listed.
        context.Reviews.Add(NewReview(99, bookingId: 99, reviewerId: 999, revieweeId: UserId, rating: 1, isPublic: false, createdAt: DateTime.UtcNow));
        await context.SaveChangesAsync();

        var profile = await CreateService(context).GetProfileAsync(UserId);

        profile.TotalReviewsReceived.Should().Be(25);
        profile.Reviews.Should().HaveCount(20);
        profile.Reviews.Should().NotContain(r => r.Comment == "private");
        profile.AverageRating.Should().Be(5m);
    }

    [Fact]
    public async Task Average_rating_is_null_when_there_are_no_public_reviews()
    {
        await using var context = CreateContext();
        SeedUser(context, UserId, status: "Active");
        await context.SaveChangesAsync();

        var profile = await CreateService(context).GetProfileAsync(UserId);

        profile.AverageRating.Should().BeNull();
        profile.TotalReviewsReceived.Should().Be(0);
    }

    [Fact]
    public async Task Reviews_are_split_by_the_role_of_the_reviewee_and_vehicle_links_are_public_only()
    {
        await using var context = CreateContext();
        SeedUser(context, UserId, status: "Active");
        context.OwnerProfiles.Add(new OwnerProfile { UserId = UserId, IsVerified = true });
        SeedVehicle(context, id: 1, ownerId: UserId, status: VehicleStatus.Approved);

        // The role split is derived from the booking (owner vs customer), so the
        // reviews need their bookings present.
        for (var i = 1; i <= 7; i++)
        {
            context.Bookings.Add(NewBooking(i, customerId: 500 + i, ownerId: UserId, status: "Completed"));
        }
        context.Bookings.Add(NewBooking(20, customerId: UserId, ownerId: 520, status: "Completed"));

        for (var i = 1; i <= 7; i++)
        {
            var review = NewReview(i, bookingId: i, reviewerId: 500 + i, revieweeId: UserId,
                rating: (byte)(i % 5 + 1), isPublic: true, createdAt: DateTime.UtcNow.AddMinutes(-i));
            review.VehicleId = 1;
            context.Reviews.Add(review);
        }

        context.Reviews.Add(NewReview(20, bookingId: 20, reviewerId: 520, revieweeId: UserId,
            rating: 5, isPublic: true, createdAt: DateTime.UtcNow));
        context.Reviews.Add(NewReview(21, bookingId: 21, reviewerId: 521, revieweeId: UserId,
            rating: 1, isPublic: false, createdAt: DateTime.UtcNow.AddMinutes(1)));
        await context.SaveChangesAsync();

        var service = CreateService(context);
        var profile = await service.GetProfileAsync(UserId);

        profile.OwnerReviewCount.Should().Be(7);
        profile.CustomerReviewCount.Should().Be(1);
        profile.TotalReviewsReceived.Should().Be(8);
        profile.Reviews.Should().OnlyContain(r => r.RevieweeRole == "Owner" || r.RevieweeRole == "Customer");

        var ownerPage1 = await service.GetReviewsAsync(UserId, revieweeIsOwner: true, page: 1, pageSize: 5, rating: null, sort: "recent");
        var ownerPage2 = await service.GetReviewsAsync(UserId, revieweeIsOwner: true, page: 2, pageSize: 5, rating: null, sort: "recent");
        var fiveStarPage = await service.GetReviewsAsync(UserId, revieweeIsOwner: true, page: 1, pageSize: 5, rating: 5, sort: "highest");
        var customerPage = await service.GetReviewsAsync(UserId, revieweeIsOwner: false, page: 1, pageSize: 5, rating: null, sort: "recent");

        ownerPage1.Total.Should().Be(7);
        ownerPage1.Reviews.Should().HaveCount(5);
        ownerPage1.Reviews.Should().OnlyContain(r => r.RevieweeRole == "Owner" && r.VehicleId == 1);
        ownerPage1.Reviews.Should().OnlyContain(r => r.VehicleName == "Honda City");
        ownerPage1.RatingCounts.Values.Sum().Should().Be(7);
        ownerPage2.Total.Should().Be(7);
        ownerPage2.Reviews.Should().HaveCount(2);
        fiveStarPage.Total.Should().Be(1);
        fiveStarPage.Reviews.Should().ContainSingle(r => r.Rating == 5);
        fiveStarPage.RatingCounts.Values.Sum().Should().Be(7);
        customerPage.Total.Should().Be(1);
        customerPage.Reviews.Should().ContainSingle(r => r.RevieweeRole == "Customer" && r.VehicleId == null);

        context.Vehicles.Single(v => v.Id == 1).Status = VehicleStatus.Pending;
        await context.SaveChangesAsync();
        var hiddenListingPage = await service.GetReviewsAsync(UserId, revieweeIsOwner: true, page: 1, pageSize: 5, rating: null, sort: "recent");
        hiddenListingPage.Reviews.Should().OnlyContain(r => r.RevieweeRole == "Owner" && r.VehicleId == null && r.VehicleName == null);
    }

    private static PublicUserProfileService CreateService(AppDbContext context)
        => new(
            new UserRepository(context, new StubEncryptionService()),
            new VehicleCatalogRepository(context),
            new BookingRepository(context));

    private static AppDbContext CreateContext()
        => new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static void SeedUser(AppDbContext context, long id, string status)
        => context.Users.Add(new User
        {
            Id = id,
            Email = $"user{id}@example.com",
            FullName = $"Người dùng {id}",
            Status = status,
            CreatedAt = DateTime.UtcNow,
        });

    private static void SeedVehicle(AppDbContext context, long id, long ownerId, string status)
    {
        var brand = new VehicleBrand { Id = (int)id, Name = "Honda", VehicleType = "Car" };
        var model = new VehicleModel { Id = (int)id, BrandId = brand.Id, Name = "City" };
        context.VehicleBrand.Add(brand);
        context.VehicleModel.Add(model);
        context.Vehicles.Add(new Vehicle
        {
            Id = id,
            OwnerId = ownerId,
            BrandId = brand.Id,
            ModelId = model.Id,
            Brand = brand,
            Model = model,
            VehicleType = "Car",
            Year = 2024,
            LicensePlate = $"51A-{id}",
            Address = "Đà Nẵng",
            PricePerDay = 500000,
            Status = status,
            CreatedAt = DateTime.UtcNow,
        });
        context.VehicleImages.Add(new VehicleImage
        {
            VehicleId = id,
            ImageUrl = $"https://cdn.example.com/{id}.jpg",
            IsPrimary = true,
        });
    }

    private static Booking NewBooking(long id, long customerId, long ownerId, string status)
        => new()
        {
            Id = id,
            BookingCode = $"BK{id}",
            CustomerId = customerId,
            OwnerId = ownerId,
            VehicleId = 1,
            StartDate = DateTime.UtcNow.AddDays(-2),
            EndDate = DateTime.UtcNow.AddDays(-1),
            TotalDays = 1,
            PickupAddress = "Đà Nẵng",
            ReturnAddress = "Đà Nẵng",
            Status = status,
        };

    private static Review NewReview(long id, long bookingId, long reviewerId, long revieweeId, byte rating, bool isPublic, DateTime createdAt)
        => new()
        {
            Id = id,
            BookingId = bookingId,
            ReviewerId = reviewerId,
            RevieweeId = revieweeId,
            Rating = rating,
            IsPublic = isPublic,
            Comment = isPublic ? "public" : "private",
            CreatedAt = createdAt,
        };

    private sealed class StubEncryptionService : IEncryptionService
    {
        public string? Encrypt(string? plainText) => plainText;
        public string? Decrypt(string? cipherTextBase64) => cipherTextBase64;
    }
}
