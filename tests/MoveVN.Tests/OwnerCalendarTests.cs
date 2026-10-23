using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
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
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Owner.Calendar;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class OwnerCalendarTests
{
    private static DateTime At(string day) => DateTime.SpecifyKind(DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc).AddHours(-7);
    private static OwnerCalendarRequest Query() => new() { FromDate = new(2026, 10, 19), ToDate = new(2026, 10, 25) };

    [Fact]
    public async Task Calendar_ScopesToOwner_AndDistinguishesHandoverOverdueBlocksAndUpcomingBookings()
    {
        await using var f = await Fixture.Create();
        var report = await f.Service.GetAsync(10, Query());
        report.Summary.Should().Be(new OwnerCalendarSummary(6, 1, 1, 1, 1, 1, 1));
        report.Vehicles.Items.Select(v => v.VehicleId).Should().NotContain(99);
        report.Vehicles.Items.Single(v => v.VehicleId == 1).NowState.Should().Be("Available");
        report.Vehicles.Items.Single(v => v.VehicleId == 2).NowState.Should().Be("Rented");
        report.Vehicles.Items.Single(v => v.VehicleId == 3).NowState.Should().Be("Overdue");
        report.Vehicles.Items.Single(v => v.VehicleId == 4).NowState.Should().Be("Blocked");
        report.Vehicles.Items.Single(v => v.VehicleId == 5).NowState.Should().Be("Reserved");
        report.Vehicles.Items.Single(v => v.VehicleId == 6).NowState.Should().Be("Unavailable");
        var json = System.Text.Json.JsonSerializer.Serialize(report);
        json.Should().NotContain("FOREIGN").And.NotContain("SECRET-CUSTOMER").And.NotContain("CustomerId").And.NotContain("TotalAmount");
        report.Vehicles.Items.SelectMany(v => v.Events).Should().NotContain(e => e.BookingId == 88 || e.BookingId == 99 || e.BookingStatus == "Cancelled");
        report.Vehicles.Items.Single(v => v.VehicleId == 3).Events.Should().Contain(e => e.Kind == "Overdue");
    }

    [Fact]
    public async Task MidnightExclusive_ActualEarlyCheckin_ReturnPreparation_AndInclusiveBlockedDays_ArePreserved()
    {
        await using var f = await Fixture.Create();
        f.Db.Bookings.Add(new() { Id = 20, OwnerId = 10, VehicleId = 1, CustomerId = 20, BookingCode = "EARLY", Status = "Completed", StartDate = At("2026-10-20T09:00"), EndDate = At("2026-10-21T12:00") });
        f.Db.BookingStatusHistory.Add(new() { BookingId = 20, ToStatus = "InProgress", CreatedAt = At("2026-10-20T08:00") });
        f.Db.InspectionReports.Add(new() { BookingId = 20, Type = "CheckOut", ActualReturnAt = At("2026-10-21T00:00") });
        await f.Db.SaveChangesAsync();
        var q = Query(); q.FromDate = q.ToDate = new(2026, 10, 20);
        var day = await f.Service.GetAsync(10, q);
        var trip = day.Vehicles.Items.Single(v => v.VehicleId == 1).Events.Single(e => e.Id == "booking-20");
        trip.StartAt.Should().Be(At("2026-10-20T08:00")); trip.EndAt.Should().Be(At("2026-10-21T00:00"));
        q.FromDate = q.ToDate = new(2026, 10, 21);
        var next = await f.Service.GetAsync(10, q);
        var events = next.Vehicles.Items.Single(v => v.VehicleId == 1).Events;
        events.Should().NotContain(e => e.Id == "booking-20");
        events.Single(e => e.Id == "after-20").EndAt.Should().Be(At("2026-10-21T01:00"));
        var blocked = next.Vehicles.Items.Single(v => v.VehicleId == 4).Events.Single(e => e.Kind == "Blocked");
        blocked.StartAt.Should().Be(At("2026-10-21T00:00")); blocked.EndAt.Should().Be(At("2026-10-24T00:00"));
    }

    [Fact]
    public async Task SummaryIsIndependentOfPagingStateAndDisplayedPeriod_AndSearchStaysOwnerScoped()
    {
        await using var f = await Fixture.Create();
        var q = Query(); q.PageSize = 1; q.Page = 2;
        var result = await f.Service.GetAsync(10, q); result.Vehicles.TotalCount.Should().Be(6); result.Vehicles.Items.Should().ContainSingle().Which.VehicleId.Should().Be(2);
        q.State = "Available"; q.Page = 1; var available = await f.Service.GetAsync(10, q);
        available.Summary.Should().Be(result.Summary); available.Vehicles.TotalCount.Should().Be(1);
        q.FromDate = new(2026, 12, 1); q.ToDate = new(2026, 12, 7);
        var future = await f.Service.GetAsync(10, q); future.Summary.Should().Be(result.Summary);
        q.State = null; q.Keyword = "43a-4"; var search = await f.Service.GetAsync(10, q);
        search.Summary.Vehicles.Should().Be(1); search.Vehicles.Items.Should().ContainSingle().Which.VehicleId.Should().Be(4);
        q.Keyword = "foreign"; (await f.Service.GetAsync(10, q)).Vehicles.Items.Should().BeEmpty();
        (await f.Service.GetAsync(12, Query())).Summary.Vehicles.Should().Be(0);
    }

    [Fact]
    public async Task ActualReturnPreparationAndEarlyHandoverUseActualClocks()
    {
        await using var f = await Fixture.Create();
        var booking = await f.Db.Bookings.SingleAsync(b => b.Id == 2);
        booking.Status = "Returned";
        f.Db.InspectionReports.Add(new() { BookingId = 2, Type = "CheckOut", ActualReturnAt = At("2026-10-22T11:30") });
        await f.Db.SaveChangesAsync();
        var result = await f.Service.GetAsync(10, Query());
        result.Vehicles.Items.Single(v => v.VehicleId == 2).NowState.Should().Be("Preparing");
        result.Summary.Rented.Should().Be(0);
        booking.Status = "InProgress"; booking.StartDate = At("2026-10-22T13:00");
        f.Db.BookingStatusHistory.Add(new() { BookingId = 2, ToStatus = "InProgress", CreatedAt = At("2026-10-22T11:00") });
        await f.Db.SaveChangesAsync();
        result = await f.Service.GetAsync(10, Query());
        var early = result.Vehicles.Items.Single(v => v.VehicleId == 2);
        early.NowState.Should().Be("Rented"); early.Events.Single(e => e.Id == "booking-2").StartAt.Should().Be(At("2026-10-22T11:00"));
    }

    [Theory]
    [InlineData("2026-10-25", "2026-10-19", 1, "", "")]
    [InlineData("2026-01-01", "2026-04-01", 1, "", "")]
    [InlineData("1999-12-31", "2000-01-01", 1, "", "")]
    [InlineData("2026-10-19", "2026-10-25", 0, "", "")]
    [InlineData("2026-10-19", "2026-10-25", 1, "Other", "")]
    [InlineData("2026-10-19", "2026-10-25", 1, "", "Hidden")]
    public async Task InvalidFiltersAreRejected(string from, string to, int page, string type, string state)
    {
        await using var f = await Fixture.Create();
        await Assert.ThrowsAsync<ArgumentException>(() => f.Service.GetAsync(10, new() { FromDate = DateOnly.Parse(from), ToDate = DateOnly.Parse(to), Page = page, VehicleType = type, State = state }));
    }

    [Theory]
    [InlineData("", HttpStatusCode.Unauthorized)]
    [InlineData("Customer", HttpStatusCode.Forbidden)]
    [InlineData("Staff", HttpStatusCode.Forbidden)]
    [InlineData("Admin", HttpStatusCode.Forbidden)]
    [InlineData("Owner", HttpStatusCode.OK)]
    public async Task ApiRequiresOwnerAndIgnoresSpoofedOwnerId(string role, HttpStatusCode expected)
    {
        await using var f = await Fixture.Create();
        using var server = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddLogging(); services.AddHttpContextAccessor(); services.AddAuthentication("CalendarTest").AddScheme<AuthenticationSchemeOptions, Auth>("CalendarTest", _ => { });
            services.AddAuthorization(); services.AddControllers().AddApplicationPart(typeof(OwnerCalendarController).Assembly);
            services.AddScoped<ICurrentUserContext, UserContext>(); services.AddSingleton<IOwnerCalendarService>(f.Service);
        }).Configure(app => { app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); app.UseEndpoints(e => e.MapControllers()); }));
        using var client = server.CreateClient(); if (role != "") client.DefaultRequestHeaders.Add("X-Test-Role", role);
        var response = await client.GetAsync("/api/owner/calendar?fromDate=2026-10-19&toDate=2026-10-25&ownerId=11");
        response.StatusCode.Should().Be(expected);
        if (role == "Owner") (await response.Content.ReadAsStringAsync()).Should().Contain("43A-1").And.NotContain("FOREIGN");
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:");
        public AppDbContext Db { get; private set; } = null!;
        public OwnerCalendarService Service => new(Db, new Clock());
        public static async Task<Fixture> Create()
        {
            var f = new Fixture(); await f.connection.OpenAsync();
            f.Db = new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(f.connection).Options); await f.Db.Database.EnsureCreatedAsync();
            f.Db.Users.AddRange(new User { Id = 10, FullName = "Owner", Email = "owner@example.invalid" }, new User { Id = 11, FullName = "FOREIGN", Email = "foreign@example.invalid" }, new User { Id = 20, FullName = "SECRET-CUSTOMER", Email = "customer@example.invalid" });
            f.Db.Set<VehicleBrand>().Add(new() { Id = 1, Name = "Honda", VehicleType = "Car" }); f.Db.Set<VehicleModel>().Add(new() { Id = 1, BrandId = 1, Name = "City" });
            foreach (var id in new long[] { 1, 2, 3, 4, 5, 6, 99 }) f.Db.Vehicles.Add(new() { Id = id, OwnerId = id == 99 ? 11 : 10, BrandId = 1, ModelId = 1, LicensePlate = id == 99 ? "FOREIGN" : "43A-" + id, VehicleType = "Car", Status = id == 6 ? "Hidden" : "Approved" });
            Booking B(long id, long v, string state, string from, string to) => new() { Id = id, VehicleId = v, OwnerId = v == 99 ? 11 : 10, CustomerId = 20, BookingCode = "BK-" + id, Status = state, StartDate = At(from), EndDate = At(to) };
            f.Db.Bookings.AddRange(B(2, 2, "InProgress", "2026-10-21T12:00", "2026-10-22T15:00"), B(3, 3, "Returning", "2026-10-19T12:00", "2026-10-21T12:00"),
                B(5, 5, "Approved", "2026-10-22T10:00", "2026-10-23T10:00"), B(6, 1, "Confirmed", "2026-10-23T09:00", "2026-10-24T09:00"), B(7, 1, "Cancelled", "2026-10-22T09:00", "2026-10-23T09:00"),
                B(88, 1, "Approved", "2026-10-22T10:00", "2026-10-23T10:00"), B(99, 99, "InProgress", "2026-10-21T10:00", "2026-10-23T10:00"));
            f.Db.Bookings.Local.Single(b => b.Id == 88).OwnerId = 11;
            f.Db.BlockedDates.Add(new() { VehicleId = 4, StartDate = new(2026, 10, 21), EndDate = new(2026, 10, 23), Reason = "Dùng riêng" });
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
            var role = Request.Headers["X-Test-Role"].ToString(); if (role == "") return Task.FromResult(AuthenticateResult.NoResult());
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Role, role), new(ClaimTypes.NameIdentifier, "10")], "CalendarTest")), "CalendarTest")));
        }
    }
}
