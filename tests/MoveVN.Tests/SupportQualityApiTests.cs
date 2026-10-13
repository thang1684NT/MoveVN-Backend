using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MoveVN.Api.Controllers;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.SupportQuality;

namespace MoveVN.Tests;

public class SupportQualityApiTests
{
    [Fact]
    public async Task Http_roles_ownership_validation_and_feedback()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var ticket = await f.AddTicketAsync();
        using var server = new TestServer(new WebHostBuilder().ConfigureServices(s =>
        {
            s.AddControllers().AddApplicationPart(typeof(SupportQualityController).Assembly);
            s.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, QualityAuth>("Test", _ => { });
            s.AddAuthorization(); s.AddHttpContextAccessor(); s.AddScoped<ICurrentUserContext, QualityUser>();
            s.AddSingleton<ISupportQualityService>(f.Service);
        }).Configure(app => { app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); app.UseEndpoints(e => e.MapControllers()); }));
        using var client = server.CreateClient(); const string root = "/api/support-quality";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(root + "/queue")).StatusCode);
        void Role(string role, long id) { client.DefaultRequestHeaders.Remove("X-Role"); client.DefaultRequestHeaders.Remove("X-User"); client.DefaultRequestHeaders.Add("X-Role", role); client.DefaultRequestHeaders.Add("X-User", id.ToString()); }
        Role("Customer", 4);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(root + "/report")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(root + "/policies")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(root + $"/tickets/{ticket.Id}")).StatusCode);
        Role("Customer", 5);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(root + $"/tickets/{ticket.Id}")).StatusCode);
        Role("Staff", 2);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(root + "/queue?staffId=3")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(root + "/report")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(root + "/policies")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(root + "/policies/Normal", new { enabled = true, responseMinutes = 60, resolutionMinutes = 120, warningMinutes = 15, version = Guid.NewGuid() })).StatusCode);
        Role("Admin", 1);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(root + "/policies")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(root + "/queue?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(root + "/report?fromDate=2020-01-01&toDate=2026-10-09")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(root + "/policies/Normal", new { enabled = true, responseMinutes = 60, resolutionMinutes = 120, warningMinutes = 15, version = Guid.NewGuid() })).StatusCode);
        await f.Tickets.UpdateStatusAsync(ticket.Id, 2, new() { Status = "Resolved" });
        Role("Customer", 4);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(root + $"/tickets/{ticket.Id}/feedback", new { rating = 5, comment = "Helpful" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(root + $"/tickets/{ticket.Id}/feedback", new { rating = 5 })).StatusCode);
    }
    private sealed class QualityAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Role"].ToString(); if (role == "") return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new(ClaimTypes.NameIdentifier, Request.Headers["X-User"].ToString()), new(ClaimTypes.Role, role)], "Test");
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), "Test")));
        }
    }
    private sealed class QualityUser(Microsoft.AspNetCore.Http.IHttpContextAccessor context) : ICurrentUserContext
    { public long? UserId => long.TryParse(context.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null; }
}
