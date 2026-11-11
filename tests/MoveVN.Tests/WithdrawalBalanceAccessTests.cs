using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using MoveVN.Api.Controllers;
using MoveVN.Api.Services;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Withdrawals.DTOs;
using MoveVN.Application.Modules.Withdrawals.Interfaces;

namespace MoveVN.Tests;

public class WithdrawalBalanceAccessTests
{
    private const string SigningKey = "withdrawal-tests-only-signing-key-32-bytes";

    [Theory]
    [InlineData("Owner")]
    [InlineData("Staff")]
    [InlineData("Customer")]
    public async Task Non_admin_cannot_read_platform_payos_balance(string role)
    {
        using var server = CreateServer();
        using var client = server.CreateClient();
        Login(client, role);

        var response = await client.GetAsync("/api/withdrawals/payos-balance");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Admin_gets_generic_error_without_internal_details()
    {
        using var server = CreateServer();
        using var client = server.CreateClient();
        Login(client, "Admin");

        var response = await client.GetAsync("/api/withdrawals/payos-balance");
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var payload = JsonDocument.Parse(body);
        var data = payload.RootElement.GetProperty("data");
        data.GetProperty("status").GetString().Should().Be("error");
        data.GetProperty("balance").GetDecimal().Should().Be(0);
        body.Should().NotContain("secret detail");
        body.Should().NotContain("InvalidOperationException");
    }

    private static TestServer CreateServer() => new(new WebHostBuilder()
        .ConfigureServices(services =>
        {
            services.AddLogging();
            services.AddHttpContextAccessor();
            services.AddScoped<ICurrentUserContext, CurrentUserContext>();
            services.AddScoped<IWithdrawalService, FailingWithdrawalService>();
            services.AddControllers().AddApplicationPart(typeof(WithdrawalsController).Assembly);
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true, ValidIssuer = "withdrawal-tests",
                    ValidateAudience = true, ValidAudience = "withdrawal-tests",
                    ValidateLifetime = true, ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey))
                });
            services.AddAuthorization();
        })
        .Configure(app =>
        {
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(endpoints => endpoints.MapControllers());
        }));

    private static void Login(HttpClient client, string role)
    {
        var token = new JwtSecurityToken("withdrawal-tests", "withdrawal-tests",
            [new Claim(ClaimTypes.NameIdentifier, "42"), new Claim(ClaimTypes.Role, role)],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
    }

    private sealed class FailingWithdrawalService : IWithdrawalService
    {
        public Task<decimal> GetPayOsBalanceAsync(CancellationToken ct = default)
            => throw new InvalidOperationException("secret detail from PayOS");

        public Task<WithdrawalRequestDto> CreateAsync(long userId, CreateWithdrawalRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<WithdrawalRequestDto> CancelAsync(long userId, long withdrawalId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<(List<WithdrawalRequestDto> Items, int TotalCount)> GetMyWithdrawalsAsync(long userId, WithdrawalListRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<WithdrawalRequestDto> GetByIdAsync(long withdrawalId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<WithdrawalRequestDto> ReconcileAsync(long withdrawalId, long actorId, CancellationToken ct = default, string actorRole = "System")
            => throw new NotSupportedException();
        public Task<(List<WithdrawalRequestDto> Items, int TotalCount)> GetAllWithdrawalsAsync(WithdrawalListRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<WithdrawalRequestDto> ApproveAsync(long withdrawalId, long staffId, ProcessWithdrawalRequest request, CancellationToken ct = default, string actorRole = "Staff")
            => throw new NotSupportedException();
        public Task<WithdrawalRequestDto> CompleteAsync(long withdrawalId, long staffId, ProcessWithdrawalRequest request, CancellationToken ct = default, string actorRole = "Staff")
            => throw new NotSupportedException();
        public Task<WithdrawalRequestDto> RejectAsync(long withdrawalId, long staffId, RejectWithdrawalRequest request, CancellationToken ct = default, string actorRole = "Staff")
            => throw new NotSupportedException();
        public Task<OwnerBankDetailsDto> GetBankAccountAsync(long userId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task RequestBankAccountOtpAsync(long userId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task VerifyBankAccountOtpAsync(long userId, VerifyBankAccountOtpRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
