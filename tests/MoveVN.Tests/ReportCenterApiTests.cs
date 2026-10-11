using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MoveVN.Api.Controllers;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.ReportCenter;

namespace MoveVN.Tests;

public class ReportCenterApiTests
{
    [Fact]
    public async Task Http_authorization_validation_private_download_and_job_lifecycle()
    {
        await using var f = new ReportCenterFixture(); await f.InitializeAsync();
        using var server = new TestServer(new WebHostBuilder().ConfigureServices(services => {
            services.AddControllers().AddApplicationPart(typeof(ReportCenterController).Assembly);
            services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, ReportAuthHandler>("Test", _ => { });
            services.AddAuthorization(); services.AddHttpContextAccessor();
            services.AddScoped<ICurrentUserContext, ReportTestUserContext>();
            services.AddSingleton<IReportCenterService>(f.Service);
        }).Configure(app => { app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); app.UseEndpoints(endpoints => endpoints.MapControllers()); }));
        using var client = server.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/reports/center/catalog")).StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-Role", "Customer");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/reports/center/catalog")).StatusCode);
        client.DefaultRequestHeaders.Remove("X-Test-Role"); client.DefaultRequestHeaders.Add("X-Test-Role", "Admin");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/reports/center/catalog")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/reports/center/jobs", new { name = "", definition = new { kind = "users" } })).StatusCode);
        var response = await client.PostAsJsonAsync("/api/reports/center/jobs", ReportCenterFixture.Request());
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var id = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("data").GetProperty("id").GetGuid();
        await f.Processor.TickAsync(CancellationToken.None);
        var download = await client.GetAsync($"/api/reports/center/jobs/{id}/download");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode); Assert.True(download.Headers.CacheControl!.NoStore);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", download.Content.Headers.ContentType!.MediaType);
        Assert.Equal(new byte[] { 1, 2, 3 }, await download.Content.ReadAsByteArrayAsync());
        client.DefaultRequestHeaders.Remove("X-Test-Role"); client.DefaultRequestHeaders.Add("X-Test-Role", "Staff");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/reports/center/catalog")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/reports/center/jobs/{id}/download")).StatusCode);
    }

    private sealed class ReportAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].ToString();
            if (role == "") return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new(ClaimTypes.NameIdentifier, role == "Staff" ? "2" : "1"), new(ClaimTypes.Role, role)], "Test");
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), "Test")));
        }
    }
    private sealed class ReportTestUserContext(Microsoft.AspNetCore.Http.IHttpContextAccessor context) : ICurrentUserContext
    {
        public long? UserId => long.TryParse(context.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    }
}
