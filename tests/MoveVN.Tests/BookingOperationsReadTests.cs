using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

public class BookingOperationsReadTests
{
    private static DateTime At(string value) => DateTimeOffset.Parse(value + "+07:00").UtcDateTime;
    private static readonly DateTime Now = At("2026-12-07T14:30:00");

    private static async Task<AppDbContext> CreateAsync()
    {
        var db = new BookingTestContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.AddRange(new User { Id = 201, FullName = "Nguyễn Minh An" }, new User { Id = 202, FullName = "Võ Thảo Vy" });
        for (var i = 1; i <= 9; i++) db.Users.Add(new User { Id = 100 + i, FullName = "Customer " + i });
        db.VehicleBrand.AddRange(new VehicleBrand { Id = 1, Name = "Toyota" }, new VehicleBrand { Id = 2, Name = "Honda" }, new VehicleBrand { Id = 3, Name = "Yamaha" });
        db.VehicleModel.AddRange(new VehicleModel { Id = 1, BrandId = 1, Name = "Vios" }, new VehicleModel { Id = 2, BrandId = 2, Name = "City" }, new VehicleModel { Id = 3, BrandId = 3, Name = "Janus" });
        db.Vehicles.AddRange(new Vehicle { Id = 11, OwnerId = 201, BrandId = 1, ModelId = 1, LicensePlate = "51K-218.46", VehicleType = "Car", Status = VehicleStatus.Approved },
            new Vehicle { Id = 22, OwnerId = 202, BrandId = 2, ModelId = 2, LicensePlate = "30K-562.18", VehicleType = "Car", Status = VehicleStatus.Approved },
            new Vehicle { Id = 33, OwnerId = 201, BrandId = 3, ModelId = 3, LicensePlate = "59S2-245.68", VehicleType = "Motorbike", Status = VehicleStatus.Approved });
        Booking Add(long id, long vehicle, long owner, string status, string start, string end, string? pickup = null, string? returned = null, bool automatic = false)
        {
            var b = new Booking { Id = id, BookingCode = "BK-" + id, CustomerId = 100 + id, OwnerId = owner, VehicleId = vehicle,
                Status = status, StartDate = At(start), EndDate = At(end), CreatedAt = At(start).AddDays(-3), TotalAmount = 1000, DepositAmount = 100 };
            db.Bookings.Add(b);
            if (pickup is not null) db.BookingStatusHistory.Add(new BookingStatusHistory { BookingId = id, ToStatus = "InProgress", ChangedBy = automatic ? null : b.CustomerId, CreatedAt = At(pickup) });
            if (returned is not null) db.InspectionReports.Add(new InspectionReport { BookingId = id, Type = "CheckOut", ActualReturnAt = At(returned), CreatedAt = At(returned).AddHours(1) });
            return b;
        }
        Add(1, 11, 201, "Completed", "2026-12-05T08:00:00", "2026-12-06T08:00:00", "2026-12-05T08:15:00", "2026-12-06T07:45:00");
        var partial = Add(2, 11, 201, "InProgress", "2026-12-06T12:00:00", "2026-12-07T12:00:00", "2026-12-06T12:10:00"); partial.DepositAmount = 300;
        Add(3, 11, 201, "Approved", "2026-12-07T19:00:00", "2026-12-08T19:00:00");
        Add(4, 22, 202, "Returned", "2026-12-06T10:00:00", "2026-12-07T10:00:00", "2026-12-06T10:02:00", "2026-12-07T09:52:00");
        Add(5, 33, 201, "Pending", "2026-12-08T09:00:00", "2026-12-09T09:00:00");
        Add(6, 11, 201, "InProgress", "2026-12-06T11:00:00", "2026-12-07T11:00:00");
        Add(7, 11, 201, "Completed", "2026-12-01T08:00:00", "2026-12-02T08:00:00", "2026-12-01T08:00:00");
        Add(8, 33, 201, "InProgress", "2026-12-07T13:00:00", "2026-12-07T16:00:00", "2026-12-07T13:15:00", automatic: true);
        Add(9, 22, 202, "Cancelled", "2026-12-07T09:00:00", "2026-12-07T11:00:00");
        db.Payments.AddRange(new Payment { BookingId = 1, Type = "BookingDeposit", Status = PaymentStatus.Paid, Amount = 100 },
            new Payment { BookingId = 2, Type = "BookingDeposit", Status = PaymentStatus.PartiallyRefunded, Amount = 300, RefundedAmount = 100 },
            new Payment { BookingId = 3, Type = "BookingDeposit", Status = PaymentStatus.Pending, Amount = 99999 },
            new Payment { BookingId = 3, Type = "Surcharge", Status = PaymentStatus.Paid, Amount = 99999 },
            new Payment { BookingId = 4, Type = "BookingDeposit", Status = PaymentStatus.Refunded, Amount = 100, RefundedAmount = 100 });
        db.AuditLogs.Add(new AuditLog { EntityType = "Booking", EntityId = 1, Action = BookingFinanceHistory.DirectReceiptAction,
            NewValue = JsonSerializer.Serialize(new BookingDirectReceipt { Amount = 200, TotalReceivedAfter = 200 }) });
        await db.SaveChangesAsync();
        return db;
    }

    private static Task<List<long>> Ids(AppDbContext db, BookingListRequest request) =>
        BookingListFilter.Apply(db.Bookings, request, db, allowPrivateSearch: true, asOfUtc: Now).OrderBy(b => b.Id).Select(b => b.Id).ToListAsync();
    private static BookingListRequest Recorded(string from, string? to = null) => new()
    {
        DateBasis = BookingDateBasis.RecordedRental,
        FromAt = new DateTimeOffset(At(from)), ToAt = new DateTimeOffset(At(to ?? from)),
    };

    [Theory]
    [InlineData("51k21846")]
    [InlineData("51K-218.46")]
    [InlineData("51 K 218 46")]
    [InlineData("51k-21846")]
    public async Task PlateSearch_NormalizesBeforeCountingAndPaging(string keyword)
    {
        await using var db = await CreateAsync();
        var result = await new BookingRepository(db).GetAllPagedAsync(new() { Keyword = keyword, Page = 2, PageSize = 2 });
        result.TotalCount.Should().Be(5); result.Items.Should().HaveCount(2);
        result.Items.Should().OnlyContain(b => b.VehicleLicensePlate == "51K-218.46" && b.VehicleType == "Car");
        db.ChangeTracker.HasChanges().Should().BeFalse();
    }

    [Theory]
    [InlineData("Toyota Vios", 5)]
    [InlineData("Customer 4", 1)]
    [InlineData("Võ Thảo Vy", 2)]
    public async Task Search_AlsoFindsVehicleAndPeople(string keyword, int expected)
    {
        await using var db = await CreateAsync();
        (await Ids(db, new() { Keyword = keyword })).Should().HaveCount(expected);
    }

    [Fact]
    public async Task RecordedRental_FindsCompletedTripsAndRangesInsideTheTrip()
    {
        await using var db = await CreateAsync();
        (await Ids(db, Recorded("2026-12-05T12:00:00", "2026-12-05T13:00:00"))).Should().Equal(1);
        (await Ids(db, Recorded("2026-12-06T07:44:00"))).Should().Equal(1);
    }

    [Fact]
    public async Task DateBasisFilters_UseTheSelectedScheduledActualOrCreatedTimestamp()
    {
        await using var db = await CreateAsync();
        DateTimeOffset From(string value) => new(At(value));
        BookingListRequest OnDay(string basis, string day) => new()
        {
            DateBasis = basis,
            FromAt = From(day + "T00:00:00"),
            ToAt = From(day + "T23:59:59.999"),
        };

        (await Ids(db, OnDay(BookingDateBasis.RentalPeriod, "2026-12-07"))).Should().Equal(2, 3, 4, 6, 8, 9);
        (await Ids(db, OnDay(BookingDateBasis.ScheduledPickup, "2026-12-07"))).Should().Equal(3, 8, 9);
        (await Ids(db, OnDay(BookingDateBasis.ScheduledReturn, "2026-12-07"))).Should().Equal(2, 4, 6, 8, 9);
        (await Ids(db, OnDay(BookingDateBasis.PickupConfirmed, "2026-12-07"))).Should().Equal(8);
        (await Ids(db, OnDay(BookingDateBasis.ActualReturn, "2026-12-07"))).Should().Equal(4);
        (await Ids(db, OnDay(BookingDateBasis.Created, "2026-12-04"))).Should().Equal(3, 8, 9);
    }

    [Fact]
    public async Task StatusAndStageFilters_ReturnOnlyTheirExpectedBookingStates()
    {
        await using var db = await CreateAsync();
        db.Bookings.Add(new Booking
        {
            Id = 10, BookingCode = "BK-10", CustomerId = 110, OwnerId = 201, VehicleId = 33,
            Status = "Returning", StartDate = At("2026-12-05T19:00:00"), EndDate = At("2026-12-06T19:00:00"),
            CreatedAt = At("2026-12-02T19:00:00"),
        });
        await db.SaveChangesAsync();

        (await Ids(db, new() { Status = "Pending" })).Should().Equal(5);
        (await Ids(db, new() { Status = "InProgress" })).Should().Equal(2, 6, 8);
        (await Ids(db, new() { Status = "Completed" })).Should().Equal(1, 7);
        (await Ids(db, new() { Status = "ReturnQueue" })).Should().Equal(4, 10);
        (await Ids(db, new() { Stage = "Upcoming" })).Should().Equal(3);
        (await Ids(db, new() { Stage = "OnTrip" })).Should().Equal(2, 6, 8);
        (await Ids(db, new() { Stage = "ReturnQueue" })).Should().Equal(4, 10);
        (await Ids(db, new() { Stage = "Closed" })).Should().Equal(1, 7, 9);
    }

    [Fact]
    public async Task RecordedRental_UsesConfirmedStartAndExclusiveActualReturn()
    {
        await using var db = await CreateAsync();
        (await Ids(db, Recorded("2026-12-05T08:10:00"))).Should().BeEmpty();
        (await Ids(db, Recorded("2026-12-05T08:15:00"))).Should().Equal(1);
        (await Ids(db, Recorded("2026-12-06T07:45:00"))).Should().BeEmpty();
    }

    [Fact]
    public async Task RecordedRental_IncludesOverdueAndDoesNotInferMissingOrFutureTimes()
    {
        await using var db = await CreateAsync();
        (await Ids(db, Recorded("2026-12-07T12:30:00"))).Should().Equal(2);
        (await Ids(db, Recorded("2026-12-07T14:30:00"))).Should().Equal(2, 8);
        (await Ids(db, Recorded("2026-12-07T15:00:00"))).Should().BeEmpty();
        (await Ids(db, new() { DateBasis = BookingDateBasis.RecordedRental })).Should().Equal(1, 2, 4, 8);
    }

    [Fact]
    public async Task RecordedRental_AllowsMinutePrecisionCheckoutAfterSecondPrecisionPickup()
    {
        await using var db = await CreateAsync();
        db.Bookings.AddRange(
            new Booking { Id = 10, BookingCode = "BK-10", CustomerId = 110, OwnerId = 201, VehicleId = 33,
                Status = "Completed", StartDate = At("2026-12-05T19:00:00"), EndDate = At("2026-12-06T19:00:00"), CreatedAt = At("2026-12-02T19:00:00") },
            new Booking { Id = 11, BookingCode = "BK-11", CustomerId = 111, OwnerId = 201, VehicleId = 33,
                Status = "Completed", StartDate = At("2026-12-05T19:00:00"), EndDate = At("2026-12-06T19:00:00"), CreatedAt = At("2026-12-02T19:00:00") });
        db.BookingStatusHistory.AddRange(
            new BookingStatusHistory { BookingId = 10, ToStatus = "InProgress", ChangedBy = 110, CreatedAt = At("2026-12-05T20:06:48") },
            new BookingStatusHistory { BookingId = 11, ToStatus = "InProgress", ChangedBy = 111, CreatedAt = At("2026-12-05T20:06:48") });
        db.InspectionReports.AddRange(
            new InspectionReport { BookingId = 10, Type = "CheckOut", ActualReturnAt = At("2026-12-05T20:06:00"), CreatedAt = At("2026-12-05T20:07:00") },
            new InspectionReport { BookingId = 11, Type = "CheckOut", ActualReturnAt = At("2026-12-05T20:05:00"), CreatedAt = At("2026-12-05T20:07:00") });
        await db.SaveChangesAsync();

        (await Ids(db, new() { DateBasis = BookingDateBasis.RecordedRental })).Should().Equal(1, 2, 4, 8, 10);
    }

    [Fact]
    public void RecordedRental_MinuteComparisonTranslatesToPostgres()
    {
        using var db = new BookingTestContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Database=unused;Username=unused;Password=unused")
            .Options);

        var sql = BookingListFilter.Apply(db.Bookings,
                new BookingListRequest { DateBasis = BookingDateBasis.RecordedRental }, db)
            .Select(booking => booking.Id)
            .ToQueryString();

        sql.Should().Contain("date_part");
    }

    [Fact]
    public async Task ReturnTimestampFilter_UsesReportTimeInsteadOfWorkflowConfirmation()
    {
        await using var db = await CreateAsync();
        (await Ids(db, new() { DateBasis = BookingDateBasis.ActualReturn, FromAt = new DateTimeOffset(At("2026-12-07T09:52:00")), ToAt = new DateTimeOffset(At("2026-12-07T09:52:00")) })).Should().Equal(4);
    }

    [Fact]
    public async Task OwnerAndCustomerScopes_AndPreDepositPlateVisibilityArePreserved()
    {
        await using var db = await CreateAsync(); var repo = new BookingRepository(db);
        var owner = await repo.GetByOwnerPagedAsync(202, new() { Keyword = "51k21846" });
        owner.TotalCount.Should().Be(0);
        var customer = await repo.GetByCustomerPagedAsync(103, new());
        customer.Items.Should().ContainSingle().Which.VehicleLicensePlate.Should().BeNull();
        (await repo.GetByCustomerPagedAsync(103, new() { Keyword = "51k21846" })).TotalCount.Should().Be(0);
        (await repo.GetByOwnerPagedAsync(201, new() { Keyword = "51k21846" })).TotalCount.Should().Be(5);
    }

    [Fact]
    public async Task DepositFilters_IgnorePendingAndSurchargePaymentsAndSubtractRefunds()
    {
        await using var db = await CreateAsync();
        (await Ids(db, new() { DepositStatus = "Paid" })).Should().Equal(1);
        (await Ids(db, new() { DepositStatus = "Partial" })).Should().Equal(2);
        (await Ids(db, new() { DepositStatus = "Unpaid" })).Should().Equal(3, 4, 5, 6, 7, 8, 9);
        var rows = await new BookingRepository(db).GetAllPagedAsync(new() { PageSize = 20 });
        rows.Items.Single(b => b.Id == 1).DirectRentalReceivedAmount.Should().Be(200);
        rows.Items.Single(b => b.Id == 2).VerifiedRentalPaidAmount.Should().Be(200);
        rows.Items.Single(b => b.Id == 3).DirectRentalReceivedAmount.Should().BeNull();
    }

    [Fact]
    public async Task SummaryAndQueues_AgreeAcrossVietnamDayAndExcludeAlreadyReportedReturns()
    {
        await using var db = await CreateAsync();
        var summary = await new BookingRepository(db).GetOperationsSummaryAsync(Now);
        summary.Pending.Should().Be(1); summary.PickupToday.Should().Be(1); summary.ReturnToday.Should().Be(4); summary.Overdue.Should().Be(1);
        (await Ids(db, new() { Queue = "Overdue" })).Should().Equal(2);
        (await Ids(db, new() { Queue = "PickupToday" })).Should().Equal(3);
        (await Ids(db, new() { Queue = "ReturnToday" })).Should().HaveCount(summary.ReturnToday);
        var automatic = (await db.ToResponse(db.Bookings.Where(b => b.Id == 8)).SingleAsync());
        automatic.PickupAutomaticallyConfirmed.Should().BeTrue();
    }

    [Fact]
    public async Task PrioritySort_KeepsCountingBeforePagingAndPutsOverdueFirst()
    {
        await using var db = await CreateAsync();
        // These fixture dates are historical; current overdue checks still prioritize trip 2.
        var result = await new BookingRepository(db).GetAllPagedAsync(new() { SortBy = "Priority", PageSize = 2 });
        result.TotalCount.Should().Be(9); result.Items.Should().HaveCount(2);
        result.Items[0].Id.Should().BeOneOf(2L, 8L);
        result.Items.Should().NotContain(b => b.Id == 6); // Missing pickup confirmation is never inferred.
    }

    [Fact]
    public async Task VietnamDayQueues_IncludeLocalMidnightAndExcludeTheNextMidnight()
    {
        await using var db = await CreateAsync();
        var atMidnight = await db.Bookings.SingleAsync(b => b.Id == 3);
        atMidnight.StartDate = At("2026-12-07T00:00:00");
        (await Ids(db, new() { Queue = "PickupToday" })).Should().Equal(3);
        atMidnight.StartDate = At("2026-12-08T00:00:00");
        await db.SaveChangesAsync();
        (await Ids(db, new() { Queue = "PickupToday" })).Should().BeEmpty();
    }

    [Fact]
    public void CombinedSearchAndTimeProjection_TranslateToPostgreSql()
    {
        using var db = new BookingTestContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Database=booking_tests;Username=test;Password=test").Options);
        var request = Recorded("2026-12-07T09:00:00"); request.Keyword = "51k21846"; request.DepositStatus = "Partial"; request.VehicleType = "Car";
        var query = BookingListFilter.Apply(db.Bookings, request, db, true, Now);
        var sql = db.ToResponse(query).OrderBy(b => b.Id).Take(10).ToQueryString();
        sql.Should().Contain("SELECT").And.Contain("LIMIT");
    }
}

public partial class BookingServiceStaffCheckInTests
{
    [Theory]
    [InlineData("range")]
    [InlineData("basis")]
    [InlineData("mixed")]
    [InlineData("legacy-basis")]
    [InlineData("type")]
    [InlineData("deposit")]
    [InlineData("stage")]
    [InlineData("queue")]
    [InlineData("sort")]
    public async Task OperationsList_ValidatesNewFiltersBeforeQuerying(string invalid)
    {
        var (service, db, _) = CreateService("Completed", true, true); await using var scope = db;
        var request = new BookingListRequest();
        switch (invalid)
        {
            case "range": request.FromAt = DateTimeOffset.UtcNow; request.ToAt = request.FromAt.Value.AddDays(-1); break;
            case "basis": request.DateBasis = "Unknown"; break;
            case "mixed": request.FromAt = DateTimeOffset.UtcNow; request.FromDate = DateOnly.FromDateTime(DateTime.UtcNow); break;
            case "legacy-basis": request.DateBasis = BookingDateBasis.RecordedRental; request.FromDate = DateOnly.FromDateTime(DateTime.UtcNow); break;
            case "type": request.VehicleType = "Unknown"; break;
            case "deposit": request.DepositStatus = "Unknown"; break;
            case "stage": request.Stage = "Unknown"; break;
            case "queue": request.Queue = "Unknown"; break;
            case "sort": request.SortBy = "Unknown"; break;
        }
        await FluentActions.Awaiting(() => service.GetAllBookingsAsync(request))
            .Should().ThrowAsync<MoveVN.Application.Common.Exceptions.ValidationException>();
    }
}
