using FluentAssertions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Withdrawals.DTOs;

namespace MoveVN.Tests;

public class WithdrawalApproveRejectTests
{
    [Fact]
    public async Task UTCID01_ApproveWithdrawal_WithPendingRequest_SetsApprovedAndLogsAudit()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Pending");
        var result = await fx.Service.ApproveAsync(10, 99, new ProcessWithdrawalRequest { Note = "approve note" });
        result.Status.Should().Be("Approved");
        fx.Withdrawals.Item.ProcessedBy.Should().Be(99);
        fx.Withdrawals.Item.ExternalTransactionRef.Should().Be("po_123");
        fx.AuditLogs.Actions.Should().Contain("Withdrawal.Approve");
    }

    [Fact]
    public async Task UTCID02_ApproveWithdrawal_WhenPayOsOutcomeUnknown_KeepsFundsReserved()
    {
        var fx = new WithdrawalFixture();
        fx.PayOs.ThrowOnPayout = true;
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Pending");
        await Assert.ThrowsAsync<PayoutOutcomeUnknownException>(() => fx.Service.ApproveAsync(10, 99, new ProcessWithdrawalRequest { Note = "manual" }));
        fx.Withdrawals.Item!.Status.Should().Be("NeedsManualReview");
    }

    [Fact]
    public async Task UTCID03_ApproveWithdrawal_WhenNotFound_ThrowsNotFound()
    {
        var fx = new WithdrawalFixture();
        await Assert.ThrowsAsync<NotFoundException>(() => fx.Service.ApproveAsync(10, 99, new ProcessWithdrawalRequest()));
    }

    [Fact]
    public async Task UTCID04_ApproveWithdrawal_WhenNotPending_ThrowsValidation()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Approved");
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.ApproveAsync(10, 99, new ProcessWithdrawalRequest()));
    }

    [Fact]
    public async Task UTCID05_RejectWithdrawal_WithPendingRequest_RefundsWalletRejectsAndNotifies()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Pending");
        var result = await fx.Service.RejectAsync(10, 99, new RejectWithdrawalRequest { Reason = "invalid bank" });
        result.Status.Should().Be("Rejected");
        fx.Wallets.Wallets.Single().Balance.Should().Be(300000m);
        fx.Notifications.Created.Should().ContainSingle();
        fx.AuditLogs.Actions.Should().Contain("Withdrawal.Reject");
    }

    [Fact]
    public async Task UTCID06_RejectWithdrawal_WithApprovedRequest_DoesNotRefundUnverifiedTransfer()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Approved");
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.RejectAsync(10, 99, new RejectWithdrawalRequest { Reason = "manual reject" }));
        fx.Wallets.Transactions.Should().BeEmpty();
    }

    [Fact]
    public async Task UTCID07_RejectWithdrawal_WhenNotFound_ThrowsNotFound()
    {
        var fx = new WithdrawalFixture();
        await Assert.ThrowsAsync<NotFoundException>(() => fx.Service.RejectAsync(10, 99, new RejectWithdrawalRequest { Reason = "not found" }));
    }

    [Fact]
    public async Task UTCID08_RejectWithdrawal_WhenCompleted_ThrowsValidation()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Completed");
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.RejectAsync(10, 99, new RejectWithdrawalRequest { Reason = "done" }));
    }

    [Fact]
    public async Task UTCID09_RejectWithdrawal_WhenWalletMissing_KeepsRequestPending()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Pending");
        fx.Wallets.Wallets.Clear();
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.RejectAsync(10, 99, new RejectWithdrawalRequest { Reason = "no wallet" }));
        fx.Withdrawals.Item.Status.Should().Be("Pending");
        fx.Notifications.Created.Should().BeEmpty();
    }
}
