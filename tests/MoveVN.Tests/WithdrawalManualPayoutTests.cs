using FluentAssertions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Withdrawals.DTOs;
using MoveVN.Domain.Enums;

namespace MoveVN.Tests;

/// <summary>
/// Luồng chi trả THỦ CÔNG: khi chưa cấu hình kênh PayOS payout (PAYOS_PAYOUT__*),
/// staff duyệt rồi tự chuyển khoản và xác nhận bằng mã giao dịch ngân hàng.
/// </summary>
public class WithdrawalManualPayoutTests
{
    private static WithdrawalFixture ManualFixture()
    {
        var fx = new WithdrawalFixture();
        fx.PayOs.PayoutConfigured = false;
        return fx;
    }

    [Fact]
    public async Task Approve_ManualMode_MarksApproved_WithoutPayoutReference()
    {
        var fx = ManualFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Pending");

        var result = await fx.Service.ApproveAsync(10, 99, new ProcessWithdrawalRequest { Note = "duyệt tay" });

        result.Status.Should().Be("Approved");
        result.IsPayoutAutomated.Should().BeFalse();
        result.ExternalTransactionRef.Should().BeNull();
        fx.Withdrawals.Item!.ProcessedBy.Should().Be(99);
        fx.AuditLogs.Actions.Should().Contain("Withdrawal.Approve");
    }

    [Fact]
    public async Task Complete_ManualMode_WithoutReference_Throws()
    {
        var fx = ManualFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Approved");

        await Assert.ThrowsAsync<ValidationException>(() =>
            fx.Service.CompleteAsync(10, 99, new ProcessWithdrawalRequest()));

        fx.Withdrawals.Item!.Status.Should().Be("Approved");
        fx.Wallets.ReservedTransaction.Status.Should().Be("Pending");
    }

    [Fact]
    public async Task Complete_ManualMode_WithReference_MarksCompletedAndNotifies()
    {
        var fx = ManualFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Approved");

        var result = await fx.Service.CompleteAsync(10, 99, new ProcessWithdrawalRequest
        {
            Note = "đã chuyển",
            ExternalTransactionRef = "FT202601010001"
        });

        result.Status.Should().Be("Completed");
        result.ExternalTransactionRef.Should().Be("FT202601010001");
        fx.Wallets.ReservedTransaction.Status.Should().Be("Completed");
        fx.Notifications.Created.Should().ContainSingle();
        fx.AuditLogs.Actions.Should().Contain("Withdrawal.Complete");
    }

    [Fact]
    public async Task Reject_ManualMode_ApprovedRequest_RefundsWallet()
    {
        var fx = ManualFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Approved");

        var result = await fx.Service.RejectAsync(10, 99, new RejectWithdrawalRequest { Reason = "sai STK" });

        result.Status.Should().Be("Rejected");
        fx.Wallets.Wallets.Single().Balance.Should().Be(300000m);
        fx.Wallets.Transactions.Should().Contain(t => t.Type == WalletTransactionType.PayoutReversal);
    }

    [Fact]
    public async Task Reconcile_ManualMode_IsNoOp()
    {
        var fx = ManualFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Approved");

        var result = await fx.Service.ReconcileAsync(10, 99);

        result.Status.Should().Be("Approved");
    }
}
