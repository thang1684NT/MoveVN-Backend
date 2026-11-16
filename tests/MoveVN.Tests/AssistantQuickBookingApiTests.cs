using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using MoveVN.Api.Controllers;

namespace MoveVN.Tests;

public sealed class AssistantQuickBookingApiTests
{
    private const string SigningKey = "quick-booking-test-signing-key-at-least-32-bytes";

    [Theory]
    [InlineData("GET", "conversations/{id}/draft")]
    [InlineData("GET", "conversations/{id}/state")]
    [InlineData("PATCH", "conversations/{id}/draft")]
    [InlineData("POST", "conversations/{id}/draft/prepare")]
    [InlineData("POST", "actions/{token}/confirm")]
    [InlineData("POST", "conversations/{id}/draft/payment-link")]
    [InlineData("GET", "payments/71/status")]
    public async Task Quick_booking_http_endpoints_reject_guests_and_non_customer_roles(string method, string route)
    {
        // Authorization must short-circuit before activating business services. This
        // TestServer deliberately registers no database, provider, jobs or booking service.
        using var server = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddLogging();
            services.AddControllers().AddApplicationPart(typeof(AssistantDraftController).Assembly);
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
                options.TokenValidationParameters = new TokenValidationParameters {
                    ValidateIssuer = true, ValidIssuer = "quick-booking-tests", ValidateAudience = true, ValidAudience = "quick-booking-tests",
                    ValidateLifetime = true, ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)) });
            services.AddAuthorization();
        }).Configure(app =>
        {
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(endpoints => endpoints.MapControllers());
        }));
        using var client = server.CreateClient();
        var url = "/api/assistant/" + route.Replace("{id}", Guid.NewGuid().ToString()).Replace("{token}", new string('A', 64));
        (await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var token = new JwtSecurityToken("quick-booking-tests", "quick-booking-tests",
            [new Claim(ClaimTypes.NameIdentifier, "3"), new Claim(ClaimTypes.Role, "Staff")],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        (await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
