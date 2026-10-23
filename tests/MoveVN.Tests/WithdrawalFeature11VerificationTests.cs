using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
using MoveVN.Api.Middleware;
using MoveVN.Api.Services;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Withdrawals.DTOs;
using MoveVN.Application.Modules.Withdrawals.Interfaces;
using MoveVN.Domain.Enums;

namespace MoveVN.Tests;

// IDs correspond to the user's single-sheet 30-case report. External services are fakes.
public class WithdrawalFeature11VerificationTests
{
    [Theory]
    [InlineData(300000, 100000)]
    [InlineData(5000, 5000)]
    public async Task Cases02_03_Create_AccountingAndBankSnapshot(decimal balance, decimal amount)
    {
        var fx = new WithdrawalFixture();
        var wallet = fx.Wallets.Wallets.Single(); wallet.Balance = balance; wallet.TotalSpent = 0;
        var dto = await fx.Service.CreateAsync(1, new CreateWithdrawalRequest { Amount = amount });
        dto.Status.Should().Be("Pending"); dto.Amount.Should().Be(amount);
        dto.BankAccountNumber.Should().Be(fx.Users.OwnerProfile!.BankAccountNumber);
        wallet.Balance.Should().Be(balance - amount); wallet.TotalSpent.Should().Be(amount);
        var tx = fx.Wallets.Transactions.Single(); tx.Type.Should().Be(WalletTransactionType.Withdrawal);
        tx.Amount.Should().Be(-amount); tx.BalanceAfter.Should().Be(balance - amount); tx.Status.Should().Be("Pending");
        fx.Withdrawals.Item!.WalletTransactionId.Should().Be(tx.Id);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Approved")]
    [InlineData("NeedsManualReview")]
    public async Task Case10_ActiveRequest_NoExtraFreeze(string status)
    {
        var fx = new WithdrawalFixture(); fx.Withdrawals.Items.Add(WithdrawalFixture.Withdrawal(status));
        var action = () => fx.Service.CreateAsync(1, new CreateWithdrawalRequest { Amount = 50000 });
        await action.Should().ThrowAsync<ValidationException>();
        fx.Withdrawals.Items.Should().ContainSingle(); fx.Wallets.Transactions.Should().BeEmpty();
        fx.Wallets.Wallets.Single().Balance.Should().Be(200000); fx.UnitOfWork.SaveChangesCallCount.Should().Be(0);
    }

    [Theory]
    [InlineData("Pending")]
    public async Task Cases12_14_Cancel_RefundAndProcessingDetails(string status)
    {
        var fx = new WithdrawalFixture(); fx.Withdrawals.Item = WithdrawalFixture.Withdrawal(status);
        fx.Wallets.Wallets.Single().TotalSpent = 100000;
        var dto = await fx.Service.CancelAsync(1, 10);
        dto.Status.Should().Be("Rejected"); dto.ProcessNote.Should().Be("Chủ yêu cầu tự hủy"); dto.ProcessedAt.Should().NotBeNull();
        fx.Wallets.Wallets.Single().Balance.Should().Be(300000); fx.Wallets.Wallets.Single().TotalSpent.Should().Be(0);
        var tx = fx.Wallets.Transactions.Single(); tx.Type.Should().Be(WalletTransactionType.PayoutReversal);
        tx.Amount.Should().Be(100000); tx.BalanceAfter.Should().Be(300000); tx.Status.Should().Be("Completed");
        tx.IdempotencyKey.Should().Be("withdrawal_cancel_refund_10");
    }

    [Theory]
    [InlineData("Approved", "po_123")]
    [InlineData("Completed", null)]
    [InlineData("Rejected", null)]
    [InlineData("NeedsManualReview", null)]
    public async Task Cases15_16_20_Cancel_ProcessedStateDoesNotRefund(string status, string? payout)
    {
        var fx = new WithdrawalFixture(); fx.Withdrawals.Item = WithdrawalFixture.Withdrawal(status);
        fx.Withdrawals.Item.ExternalTransactionRef = payout;
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CancelAsync(1, 10));
        fx.Withdrawals.Item.Status.Should().Be(status); fx.Withdrawals.Item.ExternalTransactionRef.Should().Be(payout);
        fx.Wallets.Transactions.Should().BeEmpty(); fx.Wallets.Wallets.Single().Balance.Should().Be(200000);
    }

    [Fact]
    public async Task Case17_Cancel_AnotherOwnerDoesNotRefund()
    {
        var fx = new WithdrawalFixture(); fx.Withdrawals.Item = WithdrawalFixture.Withdrawal();
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CancelAsync(2, 10));
        fx.Withdrawals.Item.Status.Should().Be("Pending"); fx.Wallets.Transactions.Should().BeEmpty();
        fx.Wallets.Wallets.Single().Balance.Should().Be(200000);
    }

    [Fact]
    public async Task Case18_Cancel_NonexistentDoesNotRefund()
    {
        var fx = new WithdrawalFixture();
        await Assert.ThrowsAsync<NotFoundException>(() => fx.Service.CancelAsync(1, 999));
        fx.Withdrawals.Updated.Should().BeNull(); fx.Wallets.Transactions.Should().BeEmpty();
        fx.Wallets.Wallets.Single().Balance.Should().Be(200000);
    }

    [Fact]
    public async Task Case19_Cancel_RepeatDoesNotRefundTwice()
    {
        var fx = new WithdrawalFixture(); fx.Withdrawals.Item = WithdrawalFixture.Withdrawal();
        fx.Wallets.Wallets.Single().TotalSpent = 100000;
        await fx.Service.CancelAsync(1, 10);
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CancelAsync(1, 10));
        fx.Wallets.Wallets.Single().Balance.Should().Be(300000); fx.Wallets.Transactions.Should().ContainSingle();
    }

    [Theory]
    [InlineData("Verified bank details")]
    [InlineData("")]
    public async Task Cases22_23_Approve_AdminAuditAndNoSecondDeduction(string note)
    {
        var fx = new WithdrawalFixture(); fx.Withdrawals.Item = WithdrawalFixture.Withdrawal();
        var dto = await fx.Service.ApproveAsync(10, 99, new ProcessWithdrawalRequest { Note = note }, actorRole: "Admin");
        dto.Status.Should().Be("Approved"); dto.ProcessedBy.Should().Be(99); dto.ProcessedAt.Should().NotBeNull();
        dto.ExternalTransactionRef.Should().Be("po_123"); dto.ProcessNote.Should().Be($"PayOS auto-payout: ID=po_123, State=SUCCEEDED. {note}");
        fx.Wallets.Wallets.Single().Balance.Should().Be(200000); fx.Wallets.Transactions.Should().BeEmpty();
        fx.WithdrawalAuditLogs.Entries.Single().ActorRole.Should().Be("Admin");
    }

    [Theory]
    [InlineData("Pending", "Bank information requires correction")]
    public async Task Cases26_28_Reject_RefundNotificationAndAdminAudit(string status, string reason)
    {
        var fx = new WithdrawalFixture(); fx.Withdrawals.Item = WithdrawalFixture.Withdrawal(status);
        fx.Wallets.Wallets.Single().TotalSpent = 100000;
        var dto = await fx.Service.RejectAsync(10, 99, new RejectWithdrawalRequest { Reason = reason }, actorRole: "Admin");
        dto.Status.Should().Be("Rejected"); dto.ProcessNote.Should().Be(reason); dto.ProcessedBy.Should().Be(99); dto.ProcessedAt.Should().NotBeNull();
        fx.Wallets.Wallets.Single().Balance.Should().Be(300000); fx.Wallets.Wallets.Single().TotalSpent.Should().Be(0);
        var tx = fx.Wallets.Transactions.Single(); tx.Amount.Should().Be(100000); tx.Type.Should().Be(WalletTransactionType.PayoutReversal);
        tx.Status.Should().Be("Completed"); tx.IdempotencyKey.Should().Be("withdrawal_refund_10");
        var notification = fx.Notifications.Created.Single(); notification.UserId.Should().Be(1); notification.Channel.Should().Be("InApp"); notification.Body.Should().Contain(reason);
        var audit = fx.WithdrawalAuditLogs.Entries.Single(); audit.ActorRole.Should().Be("Admin"); audit.OldStatus.Should().Be(status); audit.NewStatus.Should().Be("Rejected");
    }

    [Fact]
    public async Task Case29_Reject_ApprovedPayoutDoesNotRefundOrNotify()
    {
        var fx = new WithdrawalFixture(); fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Approved"); fx.Withdrawals.Item.ExternalTransactionRef = "po_123";
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.RejectAsync(10, 99, new RejectWithdrawalRequest { Reason = "Test refusal" }));
        fx.Withdrawals.Item.Status.Should().Be("Approved"); fx.Withdrawals.Item.ExternalTransactionRef.Should().Be("po_123");
        fx.Wallets.Transactions.Should().BeEmpty(); fx.Notifications.Created.Should().BeEmpty(); fx.Wallets.Wallets.Single().Balance.Should().Be(200000);
    }

    [Fact]
    public async Task Case30_Customer_ActualControllerEndpointsReturn403()
    {
        var fx = new WithdrawalFixture(); fx.Withdrawals.Item = WithdrawalFixture.Withdrawal();
        using var server = Server(fx);
        using var client = server.CreateClient(); Login(client, 2, "Customer");
        (await client.PutAsJsonAsync("/api/withdrawals/10/approve", new { note = "test" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PutAsJsonAsync("/api/withdrawals/10/reject", new { reason = "test" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        fx.UnitOfWork.SaveChangesCallCount.Should().Be(0); fx.Wallets.Transactions.Should().BeEmpty(); fx.Withdrawals.Item.Status.Should().Be("Pending");
    }

    [Fact]
    public async Task Cases17_18_19_ActualCancelEndpoint_OwnershipMissingAndRepeat()
    {
        var fx = new WithdrawalFixture(); fx.Withdrawals.Item = WithdrawalFixture.Withdrawal();
        fx.Wallets.Wallets.Single().TotalSpent = 100000;
        using var server = Server(fx); using var client = server.CreateClient();
        Login(client, 2, "Owner");
        var other = await client.PutAsync("/api/withdrawals/10/cancel", null);
        other.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var otherBody = JsonDocument.Parse(await other.Content.ReadAsStringAsync());
        otherBody.RootElement.GetProperty("errors")[0].GetString().Should().Be("Bạn không có quyền hủy yêu cầu này.");
        fx.Wallets.Transactions.Should().BeEmpty(); fx.Wallets.Wallets.Single().Balance.Should().Be(200000);
        Login(client, 1, "Owner");
        var missing = await client.PutAsync("/api/withdrawals/999/cancel", null);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var missingBody = JsonDocument.Parse(await missing.Content.ReadAsStringAsync());
        missingBody.RootElement.GetProperty("message").GetString().Should().Be("Yêu cầu rút tiền không tồn tại.");
        fx.Wallets.Transactions.Should().BeEmpty();
        (await client.PutAsync("/api/withdrawals/10/cancel", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PutAsync("/api/withdrawals/10/cancel", null)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        fx.Wallets.Transactions.Should().ContainSingle(); fx.Wallets.Wallets.Single().Balance.Should().Be(300000);
    }

    private const string SigningKey = "withdrawal_test_only_signing_key_01234567890123456789";
    private static TestServer Server(WithdrawalFixture fx) => new(new WebHostBuilder().ConfigureServices(services => {
            services.AddLogging(); services.AddHttpContextAccessor();
            services.AddScoped<ICurrentUserContext, CurrentUserContext>();
            services.AddSingleton<IWithdrawalService>(fx.Service);
            services.AddControllers().AddApplicationPart(typeof(WithdrawalsController).Assembly);
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options => options.TokenValidationParameters = new TokenValidationParameters {
                ValidateIssuer = true, ValidIssuer = "withdrawal-tests", ValidateAudience = true, ValidAudience = "withdrawal-tests",
                ValidateLifetime = true, ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey))
            }); services.AddAuthorization();
        }).Configure(app => { app.UseMiddleware<GlobalExceptionMiddleware>(); app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); app.UseEndpoints(e => e.MapControllers()); }));

    private static void Login(HttpClient client, long id, string role)
    {
        var token = new JwtSecurityToken("withdrawal-tests", "withdrawal-tests", [new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Role, role)],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
    }
}
