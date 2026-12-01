using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoveVN.Api.Controllers;
using MoveVN.Application.Modules.Owner.Analytics;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Tests;

public partial class OwnerAnalyticsTests
{
    private static async Task AddDisputes(Fixture fx)
    {
        Dispute Case(long id, long bookingId, string created, string status = "Open") => new()
        { Id = id, BookingId = bookingId, OpenedBy = 20, CreatedAt = Utc(created), Status = status, IsTrafficFine = id is 202 or 206,
            ResolvedAt = status == "Resolved" ? Utc("2026-10-07") : null };
        fx.Db.Disputes.AddRange(Case(201, 1, "2026-10-01"), Case(202, 1, "2026-10-02", "Resolved"),
            Case(203, 3, "2026-09-30 23:59"), Case(204, 99, "2026-10-03"),
            Case(205, 5, "2026-10-07 23:59"), Case(206, 1, "2026-10-08"),
            Case(207, 8, "2026-10-04"), Case(208, 2, "2026-09-20", "Resolved"));
        await fx.Db.SaveChangesAsync(); fx.Db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Per_vehicle_disputes_count_cases_and_distinct_trips_without_leaking_other_owners()
    {
        await using var fx = await Fixture.Create(); await AddDisputes(fx);
        var report = await fx.Service.GetAsync(10, Query());
        Assert.Equal(4, report.Summary.DisputesCreated);
        Assert.Equal(3, report.Summary.OpenDisputes);
        Assert.Equal(1, report.Summary.ResolvedDisputes);
        Assert.Equal(3, report.Summary.DisputedBookings);
        Assert.Equal(6, report.Summary.LifetimeDisputes);
        Assert.Equal(1, report.PreviousSummary.DisputesCreated);
        Assert.Equal(report.Summary.DisputesCreated, report.AllVehicles.Sum(v => v.DisputesCreated));
        Assert.Equal(report.Summary.LifetimeDisputes, report.AllVehicles.Sum(v => v.LifetimeDisputes));
        Assert.Empty(report.Disputes.Items); // Detailed case rows require an explicitly selected vehicle.
        Assert.False(report.IsSystemScope);
        Assert.All(report.VehicleOptions, v => Assert.NotEqual(99, v.VehicleId));
    }

    [Fact]
    public async Task Selected_vehicle_history_matches_the_period_and_has_independent_pagination()
    {
        await using var fx = await Fixture.Create(); await AddDisputes(fx);
        var query = Query(1); query.PageSize = 1; query.BookingPage = 2; query.DisputePage = 2;
        var report = await fx.Service.GetAsync(10, query);
        Assert.Equal(3, report.Summary.DisputesCreated);
        Assert.Equal(3, report.Disputes.TotalCount);
        Assert.Equal(202, Assert.Single(report.Disputes.Items).Id);
        Assert.Equal(3, report.BookingHistory.TotalCount);
        Assert.Equal(3, Assert.Single(report.BookingHistory.Items).Id);
        Assert.Equal(2, report.Disputes.Page); Assert.Equal(2, report.BookingHistory.Page);
        Assert.Equal(1, report.Vehicles.Page);
        Assert.Equal(5, report.Summary.LifetimeDisputes);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => fx.Service.GetAsync(10, Query(99)));
    }

    [Fact]
    public async Task Admin_can_inspect_each_owners_vehicle_and_empty_vehicles_are_preserved()
    {
        await using var fx = await Fixture.Create(); await AddDisputes(fx);
        var report = await fx.Service.GetAsync(Query());
        Assert.True(report.IsSystemScope); Assert.Equal(4, report.Summary.Vehicles);
        Assert.Equal(5, report.Summary.DisputesCreated);
        Assert.Contains(report.AllVehicles, v => v.VehicleId == 3 && v.DisputesCreated == 0 && v.BookingsCreated == 0);
        var foreign = await fx.Service.GetAsync(Query(99));
        Assert.Equal(204, Assert.Single(foreign.Disputes.Items).Id);
        Assert.Equal(99, Assert.Single(foreign.BookingHistory.Items).Id);
        Assert.Single(foreign.AllVehicles);
    }

    [Fact]
    public async Task Platform_ledger_is_separate_from_owner_income_and_export_has_dispute_columns()
    {
        await using var fx = await Fixture.Create(); await AddDisputes(fx);
        fx.Db.WalletTransactions.Add(new() { WalletId = 1, ReferenceId = 1, Type = WalletTransactionType.PlatformFeeRevenue,
            Status = "Completed", Amount = 100, CreatedAt = Utc("2026-10-03"), IdempotencyKey = "platform-test" });
        await fx.Db.SaveChangesAsync();
        var report = await fx.Service.GetAsync(10, Query());
        Assert.Equal(675, report.Summary.WalletIncome); Assert.Equal(100, report.Summary.PlatformRevenue);
        Assert.Equal(report.Summary.WalletIncome, report.Trend.Sum(t => t.WalletIncome));
        var bytes = await fx.Service.ExportAsync(10, Query());
        using var book = new XLWorkbook(new MemoryStream(bytes));
        var sheet = book.Worksheet("Hiệu quả xe");
        var disputesColumn = sheet.Row(1).CellsUsed().Single(c => c.GetString() == "Tranh chấp trong kỳ").Address.ColumnNumber;
        Assert.Equal(3, sheet.Cell(2, disputesColumn).GetValue<int>());
        Assert.Equal(report.Summary.Revenue!.AfterFee, sheet.Cell(2, 16).GetValue<decimal>());
        using var systemBook = new XLWorkbook(new MemoryStream(await fx.Service.ExportAsync(Query())));
        Assert.Equal(100, systemBook.Worksheet("Hiệu quả xe").Cell(2, 22).GetValue<decimal>());
    }

    [Theory]
    [InlineData("Admin", HttpStatusCode.OK)]
    [InlineData("Staff", HttpStatusCode.OK)]
    [InlineData("Owner", HttpStatusCode.Forbidden)]
    [InlineData("Customer", HttpStatusCode.Forbidden)]
    [InlineData("", HttpStatusCode.Unauthorized)]
    public async Task System_vehicle_analytics_enforces_privileged_role_on_read_and_export(string role, HttpStatusCode expected)
    {
        await using var fx = await Fixture.Create();
        using var server = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddLogging(); services.AddSingleton<IAdminVehicleAnalyticsService>(fx.Service);
            services.AddAuthentication("VehicleAnalyticsTest").AddScheme<AuthenticationSchemeOptions, Auth>("VehicleAnalyticsTest", _ => { });
            services.AddAuthorization(); services.AddControllers().AddApplicationPart(typeof(AdminVehicleAnalyticsController).Assembly);
        }).Configure(app => { app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); app.UseEndpoints(e => e.MapControllers()); }));
        using var client = server.CreateClient();
        if (role != "") client.DefaultRequestHeaders.Add("X-Test-Role", role);
        foreach (var suffix in new[] { "", "/export" })
        {
            using var response = await client.GetAsync($"/api/admin/vehicle-analytics{suffix}?fromDate=2026-10-01&toDate=2026-10-07&vehicleId=99&ownerId=10");
            Assert.Equal(expected, response.StatusCode);
            if (expected == HttpStatusCode.OK && suffix == "")
            {
                var body = await response.Content.ReadFromJsonAsync<JsonElement>();
                Assert.True(body.GetProperty("data").GetProperty("isSystemScope").GetBoolean());
            }
        }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(100001, 1)]
    public async Task Invalid_detail_pages_are_rejected(int bookingPage, int disputePage)
    {
        await using var fx = await Fixture.Create(); var query = Query(1);
        query.BookingPage = bookingPage; query.DisputePage = disputePage;
        await Assert.ThrowsAsync<ArgumentException>(() => fx.Service.GetAsync(10, query));
    }
}
