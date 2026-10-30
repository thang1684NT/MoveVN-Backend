using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MoveVN.Api.Controllers;
using MoveVN.Api.Middleware;
using MoveVN.Api.Services;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AvailabilityAlerts.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Application.Modules.AvailabilityAlerts.Services;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

// Uses the real MVC route, authorization, current-user adapter, exception middleware and service.
// TestServer runs in memory: no application startup, ports, external services or application DB.
public class VehicleAvailabilityAlertApiTests
{
    private const string Url = "/api/vehicle-availability-alerts";

    public static IEnumerable<object[]> RoleMatrix()
    {
        foreach (var operation in new[] { "GET", "POST", "DELETE" })
        foreach (var roles in new[] { "", "Customer", "Owner", "Staff", "Admin", "Unknown", "Customer,Owner", "Staff,Customer" })
            yield return [operation, roles, roles == "" ? HttpStatusCode.Unauthorized : roles.Split(',').Any(r => r is "Customer" or "Owner") ? HttpStatusCode.OK : HttpStatusCode.Forbidden];
    }

    [Theory]
    [MemberData(nameof(RoleMatrix))]
    public async Task Each_operation_enforces_role_before_data_access(string method, string roles, HttpStatusCode expected)
    {
        using var f = await Fixture.CreateAsync(); using var client = f.Client(roles);
        using var request = new HttpRequestMessage(new HttpMethod(method), method == "DELETE" ? Url + "/9999" : Url);
        if (method == "POST") request.Content = JsonContent.Create(new { vehicleId = 10, startDate = f.Start, endDate = f.End });
        using var response = await client.SendAsync(request);
        // Allowed DELETE deliberately addresses a missing record (404); allowed POST is idempotent.
        Assert.Equal(expected == HttpStatusCode.OK && method == "DELETE" ? HttpStatusCode.NotFound : expected, response.StatusCode);
        await f.WithDb(async db => { Assert.Equal(2, await db.VehicleAvailabilityAlerts.CountAsync()); Assert.Empty(await db.Notifications.ToListAsync()); });
    }

    [Theory]
    [InlineData("GET", "missing")]
    [InlineData("POST", "missing")]
    [InlineData("DELETE", "missing")]
    [InlineData("GET", "invalid")]
    [InlineData("GET", "0")]
    [InlineData("GET", "-1")]
    public async Task Authenticated_role_without_a_positive_user_id_returns_401_not_500(string method, string id)
    {
        using var f = await Fixture.CreateAsync(); using var client = f.Client("Customer", id);
        using var request = new HttpRequestMessage(new HttpMethod(method), method == "DELETE" ? Url + "/101" : Url);
        if (method == "POST") request.Content = JsonContent.Create(new { vehicleId = 10, startDate = f.Start, endDate = f.End });
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("status").GetBoolean()); Assert.Equal("401", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task List_and_post_ignore_a_user_id_supplied_by_the_client()
    {
        using var f = await Fixture.CreateAsync(); using var client = f.Client("Customer");
        using var list = await client.GetAsync(Url + "?userId=3&customerId=3&vehicleId=10&page=1&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var data = (await list.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(1, data.GetProperty("totalCount").GetInt32());
        var own = Assert.Single(data.GetProperty("items").EnumerateArray()); Assert.Equal(101, own.GetProperty("id").GetInt64());
        using var registered = await client.PostAsJsonAsync(Url, new { userId = 3, vehicleId = 10, startDate = f.Start, endDate = f.End });
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        var result = (await registered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(101, result.GetProperty("id").GetInt64());
        Assert.Equal("Active", result.GetProperty("status").GetString());
        Assert.Equal(f.Start, result.GetProperty("startDate").GetDateTime());
        Assert.Equal(f.End, result.GetProperty("endDate").GetDateTime());
    }

    [Theory]
    [InlineData(102)]
    [InlineData(9999)]
    public async Task Delete_does_not_reveal_whether_another_users_registration_exists(long id)
    {
        using var f = await Fixture.CreateAsync(); using var client = f.Client("Customer");
        using var response = await client.DeleteAsync(Url + "/" + id);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await f.WithDb(async db => { Assert.All(await db.VehicleAvailabilityAlerts.ToListAsync(), item => Assert.Equal("Active", item.Status)); });
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("{\"vehicleId\":0}")]
    [InlineData("{\"vehicleId\":-10}")]
    [InlineData("{\"vehicleId\":10,\"startDate\":\"not-a-date\"}")]
    public async Task Malformed_request_is_400_and_cannot_mutate_data(string json)
    {
        using var f = await Fixture.CreateAsync(); using var client = f.Client("Customer");
        using var response = await client.PostAsync(Url, new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await f.WithDb(async db => Assert.Equal(2, await db.VehicleAvailabilityAlerts.CountAsync()));
    }

    [Theory]
    [InlineData("missing-dates")]
    [InlineData("past")]
    [InlineData("reversed")]
    [InlineData("own-vehicle")]
    [InlineData("hidden-vehicle")]
    [InlineData("unknown-vehicle")]
    [InlineData("inactive-user")]
    [InlineData("own-booking")]
    [InlineData("free-vehicle")]
    public async Task Business_errors_are_vietnamese_422_responses_without_new_records(string scenario)
    {
        using var f = await Fixture.CreateAsync();
        var vehicleId = scenario == "unknown-vehicle" ? 999 : 10;
        var start = f.Start.AddHours(2); var end = f.End.AddHours(2); var caller = scenario == "own-vehicle" ? "2" : "1";
        if (scenario == "missing-dates") start = end = default;
        if (scenario == "past") { start = DateTime.UtcNow.AddDays(-1); end = DateTime.UtcNow.AddHours(-1); }
        if (scenario == "reversed") end = start.AddHours(-1);
        await f.WithDb(async db =>
        {
            if (scenario == "hidden-vehicle") (await db.Vehicles.SingleAsync()).Status = VehicleStatus.Hidden;
            if (scenario == "inactive-user") (await db.Users.SingleAsync(x => x.Id == 1)).Status = "Suspended";
            if (scenario == "own-booking") db.Bookings.Add(new() { VehicleId = 10, CustomerId = 1, StartDate = start, EndDate = end, Status = "Pending" });
            await db.SaveChangesAsync();
        });
        using var client = f.Client("Customer", caller);
        using var response = await client.PostAsJsonAsync(Url, new { vehicleId, startDate = start, endDate = end });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("status").GetBoolean()); Assert.Equal("422", body.GetProperty("code").GetString());
        Assert.NotEmpty(body.GetProperty("errors").EnumerateArray()); Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("traceId").GetString()));
        Assert.DoesNotContain("Exception", await response.Content.ReadAsStringAsync());
        await f.WithDb(async db => { Assert.Equal(2, await db.VehicleAvailabilityAlerts.CountAsync()); Assert.Empty(await db.Notifications.ToListAsync()); });
    }

    [Fact]
    public async Task Current_user_can_be_resolved_from_a_sub_claim()
    {
        using var f = await Fixture.CreateAsync(); using var client = f.Client("Owner", "3");
        client.DefaultRequestHeaders.Add("X-Test-Sub", "true");
        using var response = await client.GetAsync(Url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(102, Assert.Single(data.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt64());
    }

    private sealed class Fixture(TestServer server) : IDisposable
    {
        public DateTime Start { get; } = DateTime.UtcNow.Date.AddDays(20).AddHours(3);
        public DateTime End => Start.AddDays(1);
        public async Task WithDb(Func<AppDbContext, Task> action)
        {
            using var scope = server.Services.CreateScope(); await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        }
        public HttpClient Client(string roles, string id = "1")
        {
            var client = server.CreateClient();
            if (roles.Length > 0) client.DefaultRequestHeaders.Add("X-Test-Roles", roles);
            if (id != "missing") client.DefaultRequestHeaders.Add("X-Test-User", id);
            return client;
        }
        public static async Task<Fixture> CreateAsync()
        {
            var name = "availability-http-" + Guid.NewGuid().ToString("N");
            var server = new TestServer(new WebHostBuilder().ConfigureServices(services =>
            {
                services.AddLogging(); services.AddHttpContextAccessor();
                services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name));
                services.AddScoped<ICurrentUserContext, CurrentUserContext>();
                services.AddSingleton<INotificationRealtimeDispatcher, VehicleAvailabilityAlertTests.Realtime>();
                services.AddScoped<IUnitOfWork, UnitOfWork>();
                services.AddScoped<IVehicleAvailabilityAlertRepository, VehicleAvailabilityAlertRepository>();
                services.AddScoped<IVehicleAvailabilityAlertService, VehicleAvailabilityAlertService>();
                services.AddAuthentication("AvailabilityTest").AddScheme<AuthenticationSchemeOptions, TestAuth>("AvailabilityTest", _ => { });
                services.AddAuthorization(); services.AddControllers().AddApplicationPart(typeof(VehicleAvailabilityAlertsController).Assembly);
            }).Configure(app =>
            {
                app.UseMiddleware<GlobalExceptionMiddleware>(); app.UseRouting(); app.UseAuthentication(); app.UseAuthorization();
                app.UseEndpoints(e => e.MapControllers());
            }));
            var f = new Fixture(server);
            await f.WithDb(async db =>
            {
                db.Users.AddRange(new User { Id = 1, Status = "Active" }, new User { Id = 2, Status = "Active" }, new User { Id = 3, Status = "Active" });
                db.VehicleBrand.Add(new() { Id = 1, Name = "Honda", VehicleType = "Car" }); db.VehicleModel.Add(new() { Id = 1, BrandId = 1, Name = "City" });
                db.Vehicles.Add(new() { Id = 10, BrandId = 1, ModelId = 1, OwnerId = 2, Status = VehicleStatus.Approved });
                db.VehicleAvailabilityAlerts.AddRange(new() { Id = 101, UserId = 1, VehicleId = 10, StartDate = f.Start, EndDate = f.End },
                    new VehicleAvailabilityAlert { Id = 102, UserId = 3, VehicleId = 10, StartDate = f.Start, EndDate = f.End });
                await db.SaveChangesAsync();
            });
            return f;
        }
        public void Dispose() => server.Dispose();
    }

    private sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var roles = Request.Headers["X-Test-Roles"].ToString();
            if (roles.Length == 0) return Task.FromResult(AuthenticateResult.NoResult());
            var claims = roles.Split(',').Select(r => new Claim(ClaimTypes.Role, r)).ToList();
            if (Request.Headers.TryGetValue("X-Test-User", out var id)) claims.Add(new(Request.Headers.ContainsKey("X-Test-Sub") ? "sub" : ClaimTypes.NameIdentifier, id.ToString()));
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
        }
    }
}
