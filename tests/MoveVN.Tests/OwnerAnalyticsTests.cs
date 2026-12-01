using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MoveVN.Api.Controllers;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Owner.Analytics;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;
using MoveVN.Application.Modules.Owner.Analytics.Services;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public partial class OwnerAnalyticsTests
{
    private static DateTime Utc(string localDate) => DateTime.SpecifyKind(DateTime.Parse(localDate, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc).AddHours(-7);
    private static OwnerAnalyticsRequest Query(long? vehicleId = null) => new() { FromDate = new(2026, 10, 1), ToDate = new(2026, 10, 7), Granularity = "day", VehicleId = vehicleId };

    [Fact]
    public async Task Metrics_UseSeparateCreationCompletionAndLedgerClocks_AndNeverTreatDepositsAsIncome()
    {
        await using var fx = await Fixture.Create();
        var result = await fx.Service.GetAsync(10, Query());
        var m = result.Summary;
        m.BookingsCreated.Should().Be(4);
        m.ConfirmedBookings.Should().Be(2);
        m.CancelledBookings.Should().Be(1);
        m.CancellationRate.Should().Be(25);
        m.CompletedTrips.Should().Be(3);
        m.CompletedTripValue.Should().Be(6000);
        m.WalletIncome.Should().Be(675);
        m.BookingEarnings.Should().Be(650);
        m.SponsorIncome.Should().Be(50);
        m.IncomeReversals.Should().Be(-25);
        m.BookedDays.Should().Be(4); // Clipped to the period, midnight-exclusive and overlapping rentals deduplicated.
        m.FleetDays.Should().Be(18); // Two full-week vehicles + one added on October 4.
        m.UtilizationRate.Should().Be(22.22m);
        m.VehiclesWithoutBookings.Should().Be(2);
        m.AverageRating.Should().Be(5);
        m.ReviewCount.Should().Be(1);
        result.CompletedWithoutDateCount.Should().Be(1);
        result.ComparisonPeriod.FromDate.Should().Be(new DateOnly(2026, 9, 24));
        result.ComparisonPeriod.ToDate.Should().Be(new DateOnly(2026, 9, 30));
        result.PreviousSummary.CompletedTrips.Should().Be(1); // Later UpdatedAt changes do not move a completion into this period.
        result.TopBookedVehicles.Should().ContainSingle().Which.VehicleId.Should().Be(1);
        result.TopIncomeVehicles.Should().ContainSingle().Which.VehicleId.Should().Be(1);
        result.Vehicles.Items.Should().HaveCount(3);
        result.Trend.Should().HaveCount(7);
        result.Trend.Sum(x => x.BookingsCreated).Should().Be(m.BookingsCreated);
        result.Trend.Sum(x => x.CompletedTrips).Should().Be(m.CompletedTrips);
        result.Trend.Sum(x => x.WalletIncome).Should().Be(m.WalletIncome);
        result.Trend[0].BookingsCreated.Should().Be(1); // Exactly midnight in Vietnam is included.
        (await fx.Db.Bookings.SingleAsync(b => b.Id == 1)).EscrowAmount.Should().Be(999999);
    }

    [Theory]
    [InlineData("day")]
    [InlineData("week")]
    [InlineData("month")]
    public async Task GroupingPaginationAndVehicleFilter_KeepTotalsConsistent(string granularity)
    {
        await using var fx = await Fixture.Create();
        var query = Query(2); query.Granularity = granularity; query.PageSize = 1;
        var report = await fx.Service.GetAsync(10, query);
        report.Summary.WalletIncome.Should().Be(0);
        report.Summary.BookingsCreated.Should().Be(1);
        report.Summary.ConfirmedBookings.Should().Be(0);
        report.Summary.AverageRating.Should().BeNull();
        report.Vehicles.Items.Should().ContainSingle().Which.VehicleId.Should().Be(2);
        report.TopBookedVehicles.Should().BeEmpty();
        report.TopIncomeVehicles.Should().BeEmpty();
        report.VehicleOptions.Should().HaveCount(3).And.NotContain(v => v.VehicleId == 99);
        report.Trend.Sum(x => x.BookingsCreated).Should().Be(1);
        query.VehicleId = null; query.Page = 2; query.Sort = "bookings";
        var second = await fx.Service.GetAsync(10, query);
        second.Vehicles.TotalCount.Should().Be(3);
        second.Vehicles.Items.Should().ContainSingle().Which.VehicleId.Should().Be(2);
        second.Summary.WalletIncome.Should().Be(675); // Paging never alters aggregate metrics or rankings.
    }

    [Fact]
    public async Task ForeignVehicleAndForeignWalletReference_CannotLeakAnotherOwnersStatistics()
    {
        await using var fx = await Fixture.Create();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => fx.Service.GetAsync(10, Query(99)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => fx.Service.GetAsync(10, Query(999)));
        var other = await fx.Service.GetAsync(11, Query());
        other.Summary.WalletIncome.Should().Be(0); // The malformed credit lives in owner 10's wallet, not owner 11's wallet.
        other.VehicleOptions.Should().ContainSingle().Which.VehicleId.Should().Be(99);
        other.Vehicles.Items.Should().ContainSingle().Which.VehicleId.Should().Be(99);
    }

    [Fact]
    public async Task Breakdown_UsesCapturedPaymentsAndVoucherSnapshots_AndScopesEveryTabToTheOwner()
    {
        await using var fx = await Fixture.Create();
        var booking = await fx.Db.Bookings.FindAsync(1L);
        booking!.BasePrice = 1100;
        booking.DepositAmount = 300;
        booking.EscrowAmount = 320;
        booking.EscrowStatus = "Settled";
        booking.PlatformFee = 100;
        booking.PromotionCode = "MOVE";
        booking.PromotionDiscount = 100;
        fx.Db.Promotions.Add(new() { Id = 7, Code = "MOVE", Name = "MoveVN" });
        fx.Db.PromotionUsages.AddRange(
            new() { PromotionId = 7, BookingId = 1, UserId = 20, DiscountAmount = 100, OwnerPaidAmount = 40, SystemPaidAmount = 60 },
            new() { PromotionId = 7, BookingId = 2, UserId = 20, DiscountAmount = 200, IsReleased = true },
            new() { PromotionId = 7, BookingId = 99, UserId = 20, DiscountAmount = 500 });
        fx.Db.Payments.AddRange(
            new() { BookingId = 1, PayerId = 20, Type = "BookingDeposit", Amount = 300, Status = PaymentStatus.Paid, PaidAt = Utc("2026-10-01"), IdempotencyKey = "deposit-1" },
            new() { BookingId = 1, PayerId = 20, Type = "BookingDepositTopUp", Amount = 20, Status = PaymentStatus.PartiallyRefunded, PaidAt = Utc("2026-10-02"), IdempotencyKey = "topup-1" },
            new() { BookingId = 99, PayerId = 20, Type = "BookingDeposit", Amount = 900, Status = PaymentStatus.Paid, PaidAt = Utc("2026-10-01"), IdempotencyKey = "deposit-99" });
        fx.Db.WalletTransactions.Add(new() { WalletId = 1, ReferenceId = 1, Type = WalletTransactionType.Penalty,
            Status = "Completed", Amount = 350, CreatedAt = Utc("2026-10-08"), IdempotencyKey = "owner-wallet-surcharge" });
        fx.Db.BookingSurcharges.Add(new() { BookingId = 1, Status = "PaidExternal", Amount = 100, UpdatedAt = Utc("2026-10-09"),
            BookingSurchargeTerm = new() { BookingId = 1, VehicleId = booking.VehicleId, FeeType = "Cleaning", Name = "Vệ sinh", CalculationMethod = "Fixed", UnitPrice = 100 } });
        await fx.Db.SaveChangesAsync();

        var request = Query();
        var overview = await fx.Service.GetAsync(10, request);
        overview.Summary.DirectRentalPlanned.Should().Be(700);
        overview.Summary.DirectRentalIncome.Should().Be(0);
        overview.Trend.Sum(p => p.DirectRentalPlanned).Should().Be(700);
        var revenue = overview.Summary.Revenue!;
        revenue.Surcharge.Should().Be(450);
        revenue.Direct.Should().Be(800);
        revenue.BeforeFee.Should().Be(6450);
        revenue.PlatformFee.Should().Be(100);
        revenue.AfterFee.Should().Be(6350);
        overview.Trend.Sum(p => p.Revenue!.AfterFee).Should().Be(revenue.AfterFee);
        // The activity-date view excludes these October 8/9 payments from October 1–7.
        overview.Summary.WalletSurchargeIncome.Should().Be(0);
        overview.Summary.ExternalSurchargeIncome.Should().Be(0);
        overview.RecentBookings.Should().HaveCount(3).And.NotContain(b => b.VehicleId == 99);

        request.Section = "cash";
        var cash = (await fx.Service.GetBreakdownAsync(10, request)).Cash!;
        cash.BaseRental.Should().Be(1100);
        cash.DepositPaid.Should().Be(320);
        cash.Trend.Sum(p => p.DepositPaid).Should().Be(320);

        request.Section = "promotions";
        var promotion = (await fx.Service.GetBreakdownAsync(10, request)).Promotions!.Should().ContainSingle().Which;
        promotion.Trips.Should().Be(1);
        promotion.OwnerShare.Should().Be(40);
        promotion.PlatformShare.Should().Be(60);

        request.Section = "bookings";
        request.PromotionId = 7;
        request.BookingKeyword = "43A-1";
        var row = (await fx.Service.GetBreakdownAsync(10, request)).Bookings!.Items.Should().ContainSingle().Which;
        row.Id.Should().Be(1);
        row.DepositPaid.Should().Be(320);
        row.DirectPlanned.Should().Be(700);
        row.TripRevenue.Should().Be(1450);
        row.Revenue.AfterFee.Should().Be(1350);
        row.Revenue.Direct.Should().Be(800);
        row.DirectTotalReceived.Should().Be(100);
        row.DirectReceived.Should().BeNull(); // A planned balance or completed trip cannot prove receipt.
        row.SponsorIncome.Should().Be(50);
        row.PlatformShare.Should().Be(60);
        request.VehicleId = 99;
        await Assert.ThrowsAsync<KeyNotFoundException>(() => fx.Service.GetBreakdownAsync(10, request));
    }

    [Fact]
    public async Task EmptyOwnerAndNegativeCorrections_ReturnHonestEmptyAndNegativeValues()
    {
        await using var fx = await Fixture.Create();
        var empty = await fx.Service.GetAsync(12, Query());
        empty.Summary.WalletIncome.Should().Be(0);
        empty.Summary.UtilizationRate.Should().Be(0);
        empty.Summary.AverageRating.Should().BeNull();
        empty.Vehicles.TotalCount.Should().Be(0);
        empty.Trend.Should().HaveCount(7).And.OnlyContain(p => p.WalletIncome == 0);
        fx.Db.WalletTransactions.Add(new() { WalletId = 1, Type = WalletTransactionType.BookingEarningReversal,
            ReferenceId = 1, Amount = -1000, Status = "Completed", CreatedAt = Utc("2026-10-04"), IdempotencyKey = "extra-reversal" });
        await fx.Db.SaveChangesAsync();
        var adjusted = await fx.Service.GetAsync(10, Query());
        adjusted.Summary.WalletIncome.Should().Be(-325);
        adjusted.TopIncomeVehicles.Should().ContainSingle().Which.VehicleId.Should().Be(1);
        adjusted.Summary.Revenue!.AfterFee.Should().Be(6000); // Ledger corrections do not move completed-trip revenue.
        (await fx.Service.GetAsync(Query())).TopIncomeVehicles.Should().BeEmpty(); // System reporting still uses the ledger.
    }

    [Theory]
    [InlineData("2026-10-08", "2026-10-01", "day", "income", 1, 10)]
    [InlineData("2025-01-01", "2026-10-01", "day", "income", 1, 10)]
    [InlineData("2026-10-01", "2026-10-23", "day", "income", 1, 10)]
    [InlineData("2026-10-01", "2026-10-07", "year", "income", 1, 10)]
    [InlineData("2026-10-01", "2026-10-07", "day", "other", 1, 10)]
    [InlineData("2026-10-01", "2026-10-07", "day", "income", 0, 10)]
    [InlineData("2026-10-01", "2026-10-07", "day", "income", 1, 51)]
    public async Task InvalidFilters_AreRejected(string from, string to, string group, string sort, int page, int size)
    {
        await using var fx = await Fixture.Create();
        var request = new OwnerAnalyticsRequest { FromDate = DateOnly.Parse(from), ToDate = DateOnly.Parse(to), Granularity = group, Sort = sort, Page = page, PageSize = size };
        await Assert.ThrowsAsync<ArgumentException>(() => fx.Service.GetAsync(10, request));
    }

    [Fact]
    public async Task Workbook_ContainsAllFilteredVehiclesNumericMoneyAndDefinitions_WithoutExcelFormulaInjection()
    {
        await using var fx = await Fixture.Create();
        var query = Query(); query.PageSize = 1; query.Page = 3;
        var bytes = await fx.Service.ExportAsync(10, query);
        using var book = new XLWorkbook(new MemoryStream(bytes));
        book.Worksheets.Select(x => x.Name).Should().Equal("Thông tin", "Tổng quan", "Xu hướng", "Hiệu quả xe");
        var sheet = book.Worksheet("Hiệu quả xe");
        sheet.LastRowUsed()!.RowNumber().Should().Be(4);
        sheet.Cell(2, 16).GetValue<decimal>().Should().Be(6000);
        sheet.Cell(2, 16).DataType.Should().Be(XLDataType.Number);
        sheet.Cell(2, 2).GetString().Should().StartWith("=1+1");
        sheet.Cell(2, 2).HasFormula.Should().BeFalse();
        book.Worksheet("Thông tin").CellsUsed().Any(c => c.GetString().Contains("không phải lợi nhuận")).Should().BeTrue();
        var json = JsonSerializer.Serialize(await fx.Service.GetAsync(10, query), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        json.Should().NotContain("allVehicles").And.NotContain("customerId").And.NotContain("Customer");
    }

    [Theory]
    [InlineData("", HttpStatusCode.Unauthorized)]
    [InlineData("Customer", HttpStatusCode.Forbidden)]
    [InlineData("Staff", HttpStatusCode.Forbidden)]
    [InlineData("Admin", HttpStatusCode.Forbidden)]
    [InlineData("Owner", HttpStatusCode.OK)]
    public async Task Api_RequiresOwnerRoleAndUsesAuthenticatedOwner_ForBothReadAndExport(string role, HttpStatusCode expected)
    {
        await using var fx = await Fixture.Create();
        using var server = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddLogging(); services.AddHttpContextAccessor();
            services.AddAuthentication("OwnerAnalyticsTest").AddScheme<AuthenticationSchemeOptions, Auth>("OwnerAnalyticsTest", _ => { });
            services.AddAuthorization(); services.AddControllers().AddApplicationPart(typeof(OwnerAnalyticsController).Assembly);
            services.AddScoped<ICurrentUserContext, UserContext>(); services.AddSingleton<IOwnerAnalyticsService>(fx.Service);
        }).Configure(app => { app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); app.UseEndpoints(e => e.MapControllers()); }));
        using var client = server.CreateClient();
        if (role != "") client.DefaultRequestHeaders.Add("X-Test-Role", role);
        const string query = "?fromDate=2026-10-01&toDate=2026-10-07&ownerId=11";
        var response = await client.GetAsync("/api/owner/analytics" + query);
        response.StatusCode.Should().Be(expected);
        (await client.GetAsync("/api/owner/analytics/export" + query)).StatusCode.Should().Be(expected);
        (await client.GetAsync("/api/owner/analytics/breakdown" + query + "&section=bookings")).StatusCode.Should().Be(expected);
        if (role == "Owner")
        {
            var data = (await response.Content.ReadFromJsonAsync<ApiResponse<OwnerAnalyticsResponse>>())!.Data!;
            data.Summary.WalletIncome.Should().Be(675);
            data.VehicleOptions.Should().NotContain(v => v.VehicleId == 99);
            (await client.GetAsync("/api/owner/analytics" + query + "&vehicleId=99")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await client.GetAsync("/api/owner/analytics?fromDate=2026-10-01")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:");
        public AppDbContext Db { get; private set; } = null!;
        public OwnerAnalyticsService Service => new(new OwnerAnalyticsRepository(Db), new OwnerAnalyticsWorkbookWriter(), new Clock());
        public static async Task<Fixture> Create()
        {
            var f = new Fixture(); await f.connection.OpenAsync();
            f.Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(f.connection).Options);
            await f.Db.Database.EnsureCreatedAsync();
            f.Db.Users.AddRange(new User { Id = 10, FullName = "Owner A", Email = "a@example.invalid" }, new User { Id = 11, FullName = "Owner B", Email = "b@example.invalid" }, new User { Id = 20, FullName = "Customer", Email = "c@example.invalid" });
            f.Db.Set<VehicleBrand>().Add(new() { Id = 1, Name = "=1+1", VehicleType = "Car" });
            f.Db.Set<VehicleModel>().Add(new() { Id = 1, BrandId = 1, Name = "Car" });
            foreach (var id in new long[] { 1, 2, 3, 99 }) f.Db.Vehicles.Add(new() { Id = id, OwnerId = id == 99 ? 11 : 10, BrandId = 1, ModelId = 1, LicensePlate = "43A-" + id, VehicleType = "Car", Status = "Approved", CreatedAt = Utc(id == 3 ? "2026-10-04" : "2026-09-01") });
            Booking B(long id, long v, string created, string status, string start, string end, string? completed, decimal value) => new() { Id = id, VehicleId = v, OwnerId = v == 99 ? 11 : 10, CustomerId = 20, BookingCode = "BK-" + id, CreatedAt = Utc(created), UpdatedAt = Utc("2026-10-05"), Status = status, StartDate = Utc(start), EndDate = Utc(end), CompletedAt = completed == null ? null : Utc(completed), TotalAmount = value, EscrowAmount = 999999, DepositAmount = 999999 };
            f.Db.Bookings.AddRange(B(1, 1, "2026-10-01", "Completed", "2026-10-02", "2026-10-04", "2026-10-06", 1000),
                B(2, 1, "2026-09-20", "Completed", "2026-09-25", "2026-10-02", "2026-10-02", 2000),
                B(3, 1, "2026-10-02", "Approved", "2026-10-03", "2026-10-05", null, 1000),
                B(4, 1, "2026-10-03", "Cancelled", "2026-10-02", "2026-10-04", null, 1000),
                B(5, 2, "2026-10-04", "Pending", "2026-10-05", "2026-10-06", null, 1000),
                B(6, 2, "2026-09-24", "Completed", "2026-09-25", "2026-09-26", "2026-09-26", 9000),
                B(7, 2, "2026-09-01", "Completed", "2026-09-01", "2026-09-02", null, 8888),
                B(8, 1, "2026-08-01", "Completed", "2026-09-15", "2026-09-16", null, 3000),
                B(99, 99, "2026-10-01", "Completed", "2026-10-02", "2026-10-04", "2026-10-06", 999999));
            f.Db.BookingStatusHistory.AddRange(new() { BookingId = 8, ToStatus = "Completed", CreatedAt = Utc("2026-10-07") }, new() { BookingId = 8, ToStatus = "Completed", CreatedAt = Utc("2026-10-08") });
            f.Db.Wallets.AddRange(new Wallet { Id = 1, UserId = 10 }, new Wallet { Id = 2, UserId = 11 });
            var index = 0;
            void Post(long wallet, long booking, string type, decimal amount, string at = "2026-10-03", string status = "Completed") => f.Db.WalletTransactions.Add(new() { Id = ++index, WalletId = wallet, ReferenceId = booking, Type = type, Amount = amount, Status = status, CreatedAt = Utc(at), IdempotencyKey = "test-" + index });
            Post(1, 1, WalletTransactionType.BookingEarning, 250); Post(1, 2, WalletTransactionType.BookingEarning, 400);
            Post(1, 1, WalletTransactionType.SponsorSubsidy, 50); Post(1, 1, WalletTransactionType.BookingEarningReversal, -25);
            Post(1, 1, WalletTransactionType.TopUp, 999999); Post(1, 1, WalletTransactionType.Withdrawal, -999999);
            Post(1, 1, WalletTransactionType.BookingEarning, 999999, status: "Pending");
            Post(2, 1, WalletTransactionType.BookingEarning, 999999); Post(1, 99, WalletTransactionType.BookingEarning, 999999);
            Post(1, 1, WalletTransactionType.BookingEarning, 999999, "2026-10-08");
            f.Db.Reviews.AddRange(new() { BookingId = 1, VehicleId = 1, ReviewerId = 20, RevieweeId = 10, Rating = 5, IsPublic = true, CreatedAt = Utc("2026-10-06") },
                new() { BookingId = 1, VehicleId = 1, ReviewerId = 10, RevieweeId = 20, Rating = 1, IsPublic = true, CreatedAt = Utc("2026-10-06") });
            await f.Db.SaveChangesAsync(); f.Db.ChangeTracker.Clear(); return f;
        }
        public async ValueTask DisposeAsync() { await Db.DisposeAsync(); await connection.DisposeAsync(); }
    }
    private sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => new(2026, 10, 22, 5, 0, 0, TimeSpan.Zero); }
    private sealed class UserContext(IHttpContextAccessor accessor) : ICurrentUserContext { public long? UserId => long.TryParse(accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null; }
    private sealed class Auth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].ToString();
            if (role == "") return Task.FromResult(AuthenticateResult.NoResult());
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Role, role), new(ClaimTypes.NameIdentifier, "10")], "OwnerAnalyticsTest")), "OwnerAnalyticsTest")));
        }
    }
}
