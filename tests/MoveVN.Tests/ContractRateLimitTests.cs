using System.Net;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MoveVN.Api.Extensions;

namespace MoveVN.Tests;

public class ContractRateLimitTests
{
    [Fact]
    public async Task Pin_is_limited_per_user_and_other_users_keep_working()
    {
        using var server = CreateServer();
        using var client = server.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            (await SendAs(client, "/contracts/pin", "1")).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var blocked = await SendAs(client, "/contracts/pin", "1");
        blocked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        using var payload = JsonDocument.Parse(await blocked.Content.ReadAsStringAsync());
        payload.RootElement.GetProperty("code").GetString().Should().Be("429");

        (await SendAs(client, "/contracts/pin", "2")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Locking_pin_does_not_lock_unrelated_contract_endpoints()
    {
        using var server = CreateServer();
        using var client = server.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            await SendAs(client, "/contracts/pin", "1");
        }

        (await SendAs(client, "/contracts/pin", "1")).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await SendAs(client, "/contracts/write", "1")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendAs(client, "/contracts/otp-send", "1")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Otp_send_is_capped_at_five_per_ten_minutes()
    {
        using var server = CreateServer();
        using var client = server.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            (await SendAs(client, "/contracts/otp-send", "9")).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await SendAs(client, "/contracts/otp-send", "9")).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    private static Task<HttpResponseMessage> SendAs(HttpClient client, string path, string userId)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("X-Test-User", userId);
        return client.SendAsync(request);
    }

    private static TestServer CreateServer() => new(new WebHostBuilder()
        .ConfigureServices(services =>
        {
            services.AddLogging();
            services.AddRouting();
            services.AddRateLimiter(options =>
            {
                options.AddAuthPolicies();
                options.AddContractPolicies();
            });
        })
        .Configure(app =>
        {
            app.Use((context, next) =>
            {
                var userId = context.Request.Headers["X-Test-User"].ToString();
                if (!string.IsNullOrEmpty(userId))
                {
                    context.User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, userId)], "Test"));
                }

                return next();
            });
            app.UseRouting();
            app.UseRateLimiter();
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapPost("/contracts/pin", () => Results.Ok()).RequireRateLimiting("ContractPin");
                endpoints.MapPost("/contracts/write", () => Results.Ok()).RequireRateLimiting("ContractWrite");
                endpoints.MapPost("/contracts/otp-send", () => Results.Ok()).RequireRateLimiting("ContractOtpSend");
            });
        }));
}
