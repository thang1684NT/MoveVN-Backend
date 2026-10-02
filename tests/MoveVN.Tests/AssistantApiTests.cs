using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using FluentValidation.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using MoveVN.Api.Controllers;
using MoveVN.Api.Middleware;
using MoveVN.Api.Services;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.SupportTickets.Interfaces;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public class AssistantApiTests
{
    private const string SigningKey = "assistant-tests-only-signing-key-at-least-32-bytes";

    [Fact]
    public async Task Jwt_role_and_validation_are_enforced_over_http()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        using var server = Server(f);
        using var client = server.CreateClient();
        (await client.PostAsync("/api/assistant/conversations", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Login(client, 1, "Customer");
        var created = await Data(await client.PostAsync("/api/assistant/conversations", null), HttpStatusCode.OK);
        var id = created.GetProperty("id").GetGuid();
        (await client.PostAsJsonAsync($"/api/assistant/conversations/{id}/messages", new { clientMessageId = Guid.NewGuid(), content = " " }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        Login(client, 2, "Customer");
        (await client.GetAsync($"/api/assistant/conversations/{id}/messages")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PostAsync("/api/support-tickets/1/claim", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        Login(client, 3, "Staff");
        (await client.PostAsJsonAsync($"/api/assistant/conversations/{id}/handoff", new { confirmed = true, subject = "Help", message = "Help" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [AssistantPostgresFact]
    public async Task Http_customer_to_staff_roundtrip_returns_pollable_messages_and_ticket_history()
    {
        await using var f = await AssistantTestFixture.CreateAsync(true);
        using var server = Server(f);
        using var client = server.CreateClient();
        Login(client, 1, "Customer");
        var created = await Data(await client.PostAsync("/api/assistant/conversations", null), HttpStatusCode.OK);
        var id = created.GetProperty("id").GetGuid();
        var sentResponse = await client.PostAsJsonAsync($"/api/assistant/conversations/{id}/messages", new { clientMessageId = Guid.NewGuid(), content = "Policy?" });
        sentResponse.Headers.Location.Should().NotBeNull();
        var sent = await Data(sentResponse, HttpStatusCode.Accepted);
        sent.GetProperty("status").GetString().Should().Be("Queued");
        await f.Processor().ProcessPendingAsync(default);
        var result = await Data(await client.GetAsync(sentResponse.Headers.Location), HttpStatusCode.OK);
        result.GetProperty("status").GetString().Should().Be("Completed");
        result.GetProperty("answer").GetProperty("sources").GetArrayLength().Should().Be(1);
        var handoff = await Data(await client.PostAsJsonAsync($"/api/assistant/conversations/{id}/handoff",
            new { confirmed = true, subject = "Staff please", message = "Need help" }), HttpStatusCode.OK);
        var ticketId = handoff.GetProperty("ticketId").GetInt64();
        Login(client, 3, "Staff");
        await Data(await client.PostAsync($"/api/support-tickets/{ticketId}/claim", null), HttpStatusCode.OK);
        var link = await Data(await client.GetAsync($"/api/support-tickets/{ticketId}/assistant-conversation"), HttpStatusCode.OK);
        link.GetProperty("conversationId").GetGuid().Should().Be(id);
        await Data(await client.PostAsJsonAsync($"/api/support-tickets/{ticketId}/messages", new { message = "How can I help?" }), HttpStatusCode.OK);
        Login(client, 1, "Customer");
        var history = await Data(await client.GetAsync($"/api/assistant/conversations/{id}/messages"), HttpStatusCode.OK);
        history.GetProperty("items").EnumerateArray().Last().GetProperty("role").GetString().Should().Be("staff");
    }

    private static TestServer Server(AssistantTestFixture fixture) => new(new WebHostBuilder()
        .ConfigureServices(services =>
        {
            services.AddLogging();
            services.AddHttpContextAccessor();
            services.AddScoped<ICurrentUserContext, CurrentUserContext>();
            services.AddScoped<AppDbContext>(_ => fixture.NewDb());
            services.AddScoped<IAssistantService>(sp => fixture.Service(sp.GetRequiredService<AppDbContext>()));
            services.AddScoped<ISupportTicketService>(sp => fixture.Tickets(sp.GetRequiredService<AppDbContext>()));
            services.AddControllers().AddApplicationPart(typeof(AssistantController).Assembly);
            services.AddValidatorsFromAssemblyContaining<SendAssistantMessageValidator>();
            services.AddFluentValidationAutoValidation(x => x.DisableDataAnnotationsValidation = true);
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true, ValidIssuer = "assistant-tests", ValidateAudience = true, ValidAudience = "assistant-tests",
                    ValidateLifetime = true, ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey))
                });
            services.AddAuthorization();
        }).Configure(app =>
        {
            app.UseMiddleware<GlobalExceptionMiddleware>();
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(x => x.MapControllers());
        }));

    private static void Login(HttpClient client, long id, string role)
    {
        var token = new JwtSecurityToken("assistant-tests", "assistant-tests",
            [new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Role, role)],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
    }

    private static async Task<JsonElement> Data(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, body);
        return JsonDocument.Parse(body).RootElement.GetProperty("data").Clone();
    }
}
