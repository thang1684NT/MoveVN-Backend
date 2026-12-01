using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Controllers;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class ReportExplorerTests
{
    private static readonly ReportPeriod Period = new(new(2026, 9, 1), new(2026, 9, 2), "day");
    private static AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private sealed class NoActivity : IReportActivityReader
    {
        public Task<AccountActivityReport> ReadAsync(ReportPeriod p, CancellationToken ct = default) => Task.FromResult(new AccountActivityReport(false, null, null, [], []));
    }
    private static ReportExplorerService Service(AppDbContext db) => new(db, new NoActivity());
    private static async Task Seed(AppDbContext db)
    {
        var brand = new VehicleBrand { Id = 1, Name = "Toyota", VehicleType = "Car" };
        var model = new VehicleModel { Id = 1, BrandId = 1, Name = "Vios" };
        db.Set<VehicleBrand>().Add(brand); db.Set<VehicleModel>().Add(model);
        db.Users.AddRange(new User { Id = 1, FullName = "Khách An", Email = "a@test.local", CreatedAt = Period.StartUtc },
            new User { Id = 2, FullName = "Chủ Bình", Email = "b@test.local", CreatedAt = Period.StartUtc.AddDays(-1) });
        db.Vehicles.AddRange(Enumerable.Range(1, 3).Select(i => new Vehicle { Id = i, OwnerId = 2, BrandId = 1, ModelId = 1,
            Brand = brand, Model = model, VehicleType = "Car", LicensePlate = $"51A-0000{i}", CreatedAt = Period.StartUtc.AddDays(-10) }));
        await db.SaveChangesAsync();
    }
    private static Booking Booking(long id, string status, DateTime? created = null, DateTime? start = null, DateTime? end = null, long vehicleId = 1) => new()
    {
        Id = id, BookingCode = $"MV-{id}", CustomerId = 1, OwnerId = 2, VehicleId = vehicleId, Status = status,
        CreatedAt = created ?? Period.StartUtc, StartDate = start ?? Period.StartUtc, EndDate = end ?? Period.EndUtc, TotalAmount = id * 100
    };

    [Theory]
    [InlineData(0, 10, null)] [InlineData(1, 0, null)] [InlineData(1, 51, null)]
    [InlineData(100001, 10, null)] [InlineData(1, 10, "NotAStatus")]
    public void InvalidPaginationOrStatusRejected(int page, int size, string? status)
    {
        var action = () => new ReportExplorerRequest { Page = page, PageSize = size, Status = status }.Validate(new(2026, 10, 4));
        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task BookingHistoryFiltersAreIndependentOfStatusMetricsAndUseStablePagination()
    {
        await using var db = Context(); await Seed(db);
        db.Bookings.AddRange(Booking(1, "Pending"), Booking(2, "Completed"), Booking(3, "InProgress"), Booking(4, "Cancelled"),
            Booking(5, "Rejected"), Booking(6, "Approved"), Booking(7, "Completed", Period.EndUtc), Booking(8, "Pending", Period.StartUtc.AddTicks(-1)));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var report = await Service(db).BookingsAsync(Period, new() { Page = 1, PageSize = 2 });
        report.Summary.TotalCreated.Should().Be(6);
        report.Summary.StatusesInPeriod.Single(x => x.Status == "Completed").Percentage.Should().Be(16.67m);
        report.History.TotalCount.Should().Be(6);
        report.History.Items.Select(x => x.Id).Should().Equal(6L, 5L);
        var next = await Service(db).BookingsAsync(Period, new() { Page = 2, PageSize = 2 });
        next.History.Items.Select(x => x.Id).Should().Equal(4L, 3L);
        var filtered = await Service(db).BookingsAsync(Period, new() { Status = "Completed", Keyword = "KHÁCH AN" });
        filtered.History.Items.Single().Id.Should().Be(2);
        filtered.Summary.TotalCreated.Should().Be(6);
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task FinancialTotalsFollowSearchAndStatusAcrossAllPagesAndKeepOutOfPeriodTransactions()
    {
        await using var db = Context(); await Seed(db);
        var first = Booking(1, "Completed"); first.DepositAmount = 30;
        var second = Booking(2, "Completed"); second.DepositAmount = 60;
        var cancelled = Booking(3, "Cancelled"); cancelled.DepositAmount = 90;
        db.Bookings.AddRange(first, second, cancelled, Booking(4, "Completed", Period.EndUtc));
        db.Payments.AddRange(new Payment { Id = 1, BookingId = 1, Type = "BookingDeposit", Amount = 30, Status = "Paid", PaidAt = Period.EndUtc.AddDays(1) },
            new Payment { Id = 2, BookingId = 3, Type = "BookingDeposit", Amount = 90, Status = "Refunded" },
            new Payment { Id = 3, BookingId = 4, Type = "BookingDeposit", Amount = 9999, Status = "Paid" });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var report = await Service(db).BookingsAsync(Period, new() { Status = "Completed", Keyword = "KHÁCH AN", PageSize = 1 });
        report.History.Items.Should().HaveCount(1); report.History.TotalCount.Should().Be(2);
        report.Financials.BookingValue.Should().Be(300); report.Financials.DepositRequired.Should().Be(90);
        report.Financials.DirectPaymentPlanned.Should().Be(210); report.Financials.OnlineCollected.Should().Be(30);
        var next = await Service(db).BookingsAsync(Period, new() { Status = "Completed", Keyword = "KHÁCH AN", PageSize = 1, Page = 2 });
        next.Financials.Should().BeEquivalentTo(report.Financials);
        next.History.Items.Single().Financials.OnlineCollected.Should().Be(30);
        var cancelledReport = await Service(db).BookingsAsync(Period, new() { Status = "Cancelled" });
        cancelledReport.Financials.BookingValue.Should().Be(0);
        cancelledReport.Financials.OnlineRefunded.Should().Be(90);
        var empty = await Service(db).BookingsAsync(Period, new() { Keyword = "missing" });
        empty.Financials.Should().BeEquivalentTo(new BookingFinancialAmounts());
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task VehicleUsageUsesRentalOverlapDeduplicatesVehiclesAndClipsExclusiveMidnight()
    {
        await using var db = Context(); await Seed(db);
        db.Vehicles.Add(new Vehicle { Id = 4, BrandId = 1, ModelId = 1, CreatedAt = Period.EndUtc });
        db.Bookings.AddRange(
            Booking(1, "Completed", Period.StartUtc.AddDays(-10), Period.StartUtc.AddDays(-1), Period.StartUtc.AddDays(1)),
            Booking(2, "InProgress", start: Period.StartUtc.AddHours(2), end: Period.EndUtc, vehicleId: 1),
            Booking(3, "Approved", start: Period.StartUtc.AddDays(1), end: Period.EndUtc, vehicleId: 2),
            Booking(4, "Pending", vehicleId: 3), Booking(5, "Cancelled", vehicleId: 3), Booking(6, "Rejected", vehicleId: 3),
            Booking(7, "Completed", start: Period.EndUtc, end: Period.EndUtc.AddDays(1), vehicleId: 3),
            Booking(8, "Completed", start: Period.StartUtc.AddDays(-1), end: Period.StartUtc, vehicleId: 3),
            Booking(9, "Confirmed", start: Period.StartUtc, end: Period.StartUtc, vehicleId: 3),
            Booking(10, "Completed", created: Period.EndUtc, vehicleId: 3));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var report = await Service(db).VehiclesAsync(Period, new());
        report.TotalVehicles.Should().Be(3); report.VehiclesWithBookings.Should().Be(2); report.VehiclesWithoutBookings.Should().Be(1);
        report.Daily.Select(x => x.VehiclesWithBookings).Should().Equal(1, 2);
        report.Daily.Select(x => x.Bookings).Should().Equal(2, 2);
        report.Vehicles.Items.Single(x => x.VehicleId == 1).BookedDays.Should().Be(2);
        report.Vehicles.Items.Single(x => x.VehicleId == 1).Bookings.Should().Be(2);
        var idle = await Service(db).VehiclesAsync(Period, new() { OnlyWithoutBookings = true, Keyword = "00003" });
        idle.Vehicles.TotalCount.Should().Be(1); idle.Vehicles.Items.Single().VehicleId.Should().Be(3);
        idle.VehiclesWithBookings.Should().Be(2); db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task NewAccountsUseCreationPeriodAndCurrentRolesWithoutInventingActivity()
    {
        await using var db = Context(); await Seed(db);
        db.Users.AddRange(new User { Id = 3, FullName = "Khách Châu", Email = "c@test.local", CreatedAt = Period.StartUtc.AddDays(1) },
            new User { Id = 4, FullName = "Ngoài kỳ", Email = "d@test.local", CreatedAt = Period.EndUtc });
        db.Roles.Add(new Role { Id = 1, Name = "Customer" }); db.UserRoles.Add(new UserRole { Id = 1, UserId = 3, RoleId = 1 });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var report = await Service(db).UsersAsync(Period, new() { Keyword = "CHÂU" });
        report.NewAccounts.Should().Be(2); report.NewAccountTrend.Select(x => x.NewAccounts).Should().Equal(1, 1);
        report.Accounts.Items.Single().Roles.Should().Equal("Customer"); report.Accounts.TotalCount.Should().Be(1);
        report.Activity.Available.Should().BeFalse(); report.Activity.TotalEvents.Should().BeNull(); report.Activity.ActiveUsers.Should().BeNull();
        var month = await Service(db).UsersAsync(Period with { Granularity = "month" }, new());
        month.NewAccountTrend.Single().NewAccounts.Should().Be(2); db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task EmptyReportsReturnZeroAndZeroFilledSeriesEvenForOutOfRangePages()
    {
        await using var db = Context(); var service = Service(db);
        var bookings = await service.BookingsAsync(Period, new() { Page = 10 });
        bookings.Summary.StatusesInPeriod.Should().OnlyContain(x => x.Count == 0 && x.Percentage == 0);
        bookings.History.Items.Should().BeEmpty();
        var vehicles = await service.VehiclesAsync(Period, new()); vehicles.Daily.Should().HaveCount(2);
        vehicles.Daily.Should().OnlyContain(x => x.Bookings == 0 && x.VehiclesWithBookings == 0);
        var users = await service.UsersAsync(Period, new()); users.NewAccountTrend.Should().OnlyContain(x => x.NewAccounts == 0);
    }

    [Fact]
    public async Task VehicleGroupSummariesCoverTheWholePeriodRegardlessOfTableFiltersOrPage()
    {
        await using var db = Context(); await Seed(db);
        var secondBrand = new VehicleBrand { Id = 2, Name = "Toyota", VehicleType = "Motorbike" };
        var secondModel = new VehicleModel { Id = 2, BrandId = 2, Name = "Vios" };
        var thirdBrand = new VehicleBrand { Id = 3, Name = "Hyundai", VehicleType = "Car" };
        var thirdModel = new VehicleModel { Id = 3, BrandId = 3, Name = "Accent" };
        db.Set<VehicleBrand>().AddRange(secondBrand, thirdBrand);
        db.Set<VehicleModel>().AddRange(secondModel, thirdModel);
        db.Set<VehicleModelVariant>().AddRange(
            new VehicleModelVariant { Id = 1, ModelId = 1, Name = "1.5G", VehicleType = "Car" },
            new VehicleModelVariant { Id = 2, ModelId = 2, Name = "1.5G", VehicleType = "Motorbike" });
        (await db.Vehicles.SingleAsync(v => v.Id == 1)).VariantId = 1;
        db.Vehicles.AddRange(
            new Vehicle { Id = 4, OwnerId = 2, BrandId = 2, ModelId = 2, Brand = secondBrand, Model = secondModel,
                VariantId = 2, VehicleType = "Motorbike", LicensePlate = "BIKE-4", CreatedAt = Period.StartUtc.AddDays(-1) },
            new Vehicle { Id = 5, OwnerId = 2, BrandId = 3, ModelId = 3, Brand = thirdBrand, Model = thirdModel,
                VehicleType = "Car", LicensePlate = "CAR-5", CreatedAt = Period.StartUtc.AddDays(-1) },
            new Vehicle { Id = 6, OwnerId = 2, BrandId = 1, ModelId = 1,
                VehicleType = "Car", LicensePlate = "IDLE-6", CreatedAt = Period.StartUtc.AddDays(-1) },
            new Vehicle { Id = 7, OwnerId = 2, BrandId = 1, ModelId = 1,
                VehicleType = "Car", LicensePlate = "FUTURE-7", CreatedAt = Period.EndUtc });
        db.Bookings.AddRange(
            Booking(1, "Completed", Period.StartUtc.AddDays(-10), Period.StartUtc.AddDays(-1), Period.StartUtc.AddDays(1)),
            Booking(2, "InProgress", start: Period.StartUtc.AddHours(2)),
            Booking(3, "Approved", start: Period.StartUtc.AddDays(1), vehicleId: 2),
            Booking(4, "Pending", vehicleId: 3), Booking(5, "Cancelled", vehicleId: 3),
            Booking(6, "Completed", vehicleId: 4), Booking(7, "Confirmed", vehicleId: 5),
            Booking(8, "Rejected", vehicleId: 5),
            Booking(9, "Completed", start: Period.EndUtc, end: Period.EndUtc.AddDays(1), vehicleId: 5),
            Booking(10, "Completed", start: Period.StartUtc.AddDays(-1), end: Period.StartUtc, vehicleId: 5),
            Booking(11, "Completed", vehicleId: 7));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();

        var report = await Service(db).VehiclesAsync(Period, new() { Page = 1, PageSize = 1 });
        report.Vehicles.Items.Should().HaveCount(1);
        report.Brands.Should().HaveCount(3); // Equal display names must not merge different brand IDs.
        report.Models.Should().HaveCount(3); // Identical model/variant names retain their catalog identity.
        report.Variants.Should().HaveCount(4);
        report.Types.Should().HaveCount(2);
        foreach (var groups in new[] { report.Brands, report.Models, report.Variants, report.Types })
        {
            groups.Sum(g => g.VehicleCount).Should().Be(6);
            groups.Sum(g => g.VehiclesWithBookings).Should().Be(4);
            groups.Sum(g => g.Bookings).Should().Be(5);
            groups.Sum(g => g.BookingValue).Should().Be(1900);
            groups.Sum(g => g.BookedDays).Should().Be(7);
        }
        var vios = report.Models.Single(g => g.Key == "1");
        vios.BrandName.Should().Be("Toyota"); vios.Name.Should().Be("Vios"); vios.BookingValue.Should().Be(600);
        var specified = report.Variants.Single(g => g.Key == "variant-1");
        specified.Name.Should().Be("1.5G"); specified.ModelName.Should().Be("Vios"); specified.Bookings.Should().Be(2);
        var unspecified = report.Variants.Single(g => g.Key == "model-1-unspecified");
        unspecified.Name.Should().BeEmpty(); unspecified.VehicleCount.Should().Be(3); unspecified.Bookings.Should().Be(1);
        report.Brands.Sum(g => g.VehicleCount).Should().Be(report.TotalVehicles).And.Be(6);
        report.Types.Sum(g => g.VehiclesWithBookings).Should().Be(report.VehiclesWithBookings).And.Be(4);
        report.Brands.Sum(g => g.Bookings).Should().Be(5);
        report.Types.Sum(g => g.BookingValue).Should().Be(1900);
        report.Types.Sum(g => g.BookedDays).Should().Be(report.Daily.Sum(d => d.VehiclesWithBookings)).And.Be(7);
        var toyota = report.Brands.Single(g => g.Key == "1");
        toyota.VehicleCount.Should().Be(4); toyota.VehiclesWithBookings.Should().Be(2);
        toyota.Bookings.Should().Be(3); toyota.BookedDays.Should().Be(3); toyota.BookingValue.Should().Be(600);
        var cars = report.Types.Single(g => g.Key == "Car");
        cars.VehicleCount.Should().Be(5); cars.Bookings.Should().Be(4); cars.BookingValue.Should().Be(1300);

        var filtered = await Service(db).VehiclesAsync(Period, new() { Page = 20, PageSize = 1, Keyword = "no-match", OnlyWithoutBookings = true });
        filtered.Vehicles.Items.Should().BeEmpty();
        filtered.Brands.Should().Equal(report.Brands); filtered.Types.Should().Equal(report.Types);
        filtered.Models.Should().Equal(report.Models); filtered.Variants.Should().Equal(report.Variants);
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task VehicleGroupsIncludeIdleFleetAndReturnNoInventedActivity()
    {
        await using var db = Context(); await Seed(db); db.ChangeTracker.Clear();
        var report = await Service(db).VehiclesAsync(Period, new());
        report.Brands.Single().VehicleCount.Should().Be(3);
        report.Types.Single().VehicleCount.Should().Be(3);
        report.Models.Single().VehicleCount.Should().Be(3);
        report.Variants.Single().VehicleCount.Should().Be(3);
        report.Brands.Concat(report.Types).Concat(report.Models).Concat(report.Variants).Should().OnlyContain(g => g.Bookings == 0
            && g.BookedDays == 0 && g.BookingValue == 0 && g.VehiclesWithBookings == 0);
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task VehicleScopeFiltersApplyToMetricsSeriesGroupsAndRowsWhileKeepingAllChoices()
    {
        await using var db = Context(); await Seed(db);
        db.Set<Area>().AddRange(new Area { Id = 1, Province = "Hà Nội" }, new Area { Id = 2, Province = "Đà Nẵng" });
        db.Set<VehicleBrand>().Add(new VehicleBrand { Id = 2, Name = "Honda", VehicleType = "Motorbike" });
        db.Set<VehicleModel>().AddRange(new VehicleModel { Id = 2, BrandId = 1, Name = "Corolla" },
            new VehicleModel { Id = 3, BrandId = 2, Name = "Vision" });
        (await db.Vehicles.SingleAsync(v => v.Id == 1)).AreaId = 1;
        var second = await db.Vehicles.SingleAsync(v => v.Id == 2); second.AreaId = 2; second.ModelId = 2;
        (await db.Vehicles.SingleAsync(v => v.Id == 3)).AreaId = 1;
        db.Vehicles.AddRange(new Vehicle { Id = 4, OwnerId = 2, BrandId = 2, ModelId = 3, AreaId = 1,
            VehicleType = "Motorbike", LicensePlate = "BIKE-4", CreatedAt = Period.StartUtc.AddDays(-1) },
            new Vehicle { Id = 5, OwnerId = 2, BrandId = 2, ModelId = 3, VehicleType = "Motorbike",
                LicensePlate = "NO-AREA", CreatedAt = Period.StartUtc.AddDays(-1) });
        db.Bookings.AddRange(Booking(1, "Completed"), Booking(2, "Confirmed", vehicleId: 2),
            Booking(3, "Approved", vehicleId: 4), Booking(4, "Pending", vehicleId: 3));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();

        var selected = await Service(db).VehiclesAsync(Period, new() { VehicleType = "Car", BrandId = 1, ModelId = 1, City = " Hà Nội " });
        selected.TotalVehicles.Should().Be(2); selected.VehiclesWithBookings.Should().Be(1); selected.VehiclesWithoutBookings.Should().Be(1);
        selected.Vehicles.Items.Select(v => v.VehicleId).Should().Equal(1L, 3L);
        selected.Daily.Should().OnlyContain(day => day.Bookings == 1 && day.VehiclesWithBookings == 1);
        foreach (var groups in new[] { selected.Brands, selected.Models, selected.Variants, selected.Types })
        {
            var group = groups.Should().ContainSingle().Subject;
            group.VehicleCount.Should().Be(2); group.VehiclesWithBookings.Should().Be(1);
            group.Bookings.Should().Be(1); group.BookedDays.Should().Be(2); group.BookingValue.Should().Be(100);
        }
        selected.FilterOptions.VehicleTypes.Should().BeEquivalentTo(new[] { "Car", "Motorbike" });
        selected.FilterOptions.Brands.Should().HaveCount(2);
        selected.FilterOptions.Models.Should().HaveCount(3);
        selected.FilterOptions.Cities.Should().BeEquivalentTo(new[] { "Hà Nội", "Đà Nẵng" });

        var byType = await Service(db).VehiclesAsync(Period, new() { VehicleType = "Motorbike" });
        byType.TotalVehicles.Should().Be(2); byType.Vehicles.Items.Select(v => v.VehicleId).Should().BeEquivalentTo(new[] { 4L, 5L });
        var byBrand = await Service(db).VehiclesAsync(Period, new() { BrandId = 2 });
        byBrand.TotalVehicles.Should().Be(2);
        var byModel = await Service(db).VehiclesAsync(Period, new() { ModelId = 2 });
        byModel.TotalVehicles.Should().Be(1); byModel.Vehicles.Items.Single().VehicleId.Should().Be(2);
        var byCity = await Service(db).VehiclesAsync(Period, new() { City = "Hà Nội" });
        byCity.TotalVehicles.Should().Be(3); byCity.VehiclesWithBookings.Should().Be(2);

        var idle = await Service(db).VehiclesAsync(Period, new() { City = "Hà Nội", OnlyWithoutBookings = true, Keyword = "00003" });
        idle.TotalVehicles.Should().Be(3); idle.Vehicles.Items.Single().VehicleId.Should().Be(3);
        var empty = await Service(db).VehiclesAsync(Period, new() { BrandId = 2, ModelId = 1 });
        empty.TotalVehicles.Should().Be(0); empty.Vehicles.Items.Should().BeEmpty(); empty.Brands.Should().BeEmpty();
        empty.Daily.Should().OnlyContain(day => day.Bookings == 0 && day.VehiclesWithBookings == 0);
        empty.FilterOptions.Cities.Should().Equal(selected.FilterOptions.Cities);
        empty.FilterOptions.Models.Should().Equal(selected.FilterOptions.Models);
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Theory]
    [InlineData("Truck", null, null, 0)]
    [InlineData(null, 0, null, 0)]
    [InlineData(null, null, -1, 0)]
    [InlineData(null, null, null, 101)]
    public void InvalidVehicleScopeIsRejected(string? type, int? brandId, int? modelId, int cityLength)
    {
        var request = new ReportExplorerRequest { VehicleType = type, BrandId = brandId, ModelId = modelId, City = new string('x', cityLength) };
        var action = () => request.Validate(new(2026, 10, 4));
        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task MissingMongoConfigurationReturnsUnavailableRatherThanZero()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        var report = await new ReportActivityReader(provider, NullLogger<ReportActivityReader>.Instance).ReadAsync(Period);
        report.Available.Should().BeFalse(); report.TotalEvents.Should().BeNull(); report.Trend.Should().BeEmpty();
    }

    [Fact]
    public async Task ControllerAuthorizesBothRolesAndValidatesBeforeCallingQueries()
    {
        typeof(ReportExplorerController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Roles.Should().Be("Admin,Staff");
        var controller = new ReportExplorerController(null!);
        var invalid = new ReportExplorerRequest { Page = 0 };
        (await controller.Bookings(invalid, default)).Result.Should().BeOfType<BadRequestObjectResult>();
        (await controller.Vehicles(invalid, default)).Result.Should().BeOfType<BadRequestObjectResult>();
        (await controller.Users(invalid, default)).Result.Should().BeOfType<BadRequestObjectResult>();
    }
}
