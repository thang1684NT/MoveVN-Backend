using FluentAssertions;
using MoveVN.Application.Common.Exceptions;

namespace MoveVN.Tests;

public class WithdrawalCancelTests
{
    [Fact]
    public async Task UTCID01_CancelWithdrawal_WithPendingRequest_RefundsWalletAndRejectsRequest()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Pending");
        var result = await fx.Service.CancelAsync(1, 10);
        result.Status.Should().Be("Rejected");
        fx.Wallets.Wallets.Single().Balance.Should().Be(300000m);
        fx.Wallets.Transactions.Should().ContainSingle();
        fx.Withdrawals.Updated.Should().BeSameAs(fx.Withdrawals.Item);
    }

    [Fact]
    public async Task UTCID02_CancelWithdrawal_WithApprovedRequest_RefundsWalletAndRejectsRequest()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Approved");
        var result = await fx.Service.CancelAsync(1, 10);
        result.Status.Should().Be("Rejected");
    }

    [Fact]
    public async Task UTCID03_CancelWithdrawal_WhenNotFound_ThrowsNotFound()
    {
        var fx = new WithdrawalFixture();
        await Assert.ThrowsAsync<NotFoundException>(() => fx.Service.CancelAsync(1, 10));
    }

    [Fact]
    public async Task UTCID04_CancelWithdrawal_WhenUserMismatch_ThrowsValidation()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Pending");
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CancelAsync(99, 10));
    }

    [Fact]
    public async Task UTCID05_CancelWithdrawal_WhenCompleted_ThrowsValidation()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Completed");
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CancelAsync(1, 10));
    }

    [Fact]
    public async Task UTCID06_CancelWithdrawal_WhenWalletMissing_StillRejectsRequest()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Item = WithdrawalFixture.Withdrawal("Pending");
        fx.Wallets.Wallets.Clear();
        var result = await fx.Service.CancelAsync(1, 10);
        result.Status.Should().Be("Rejected");
        fx.Wallets.Transactions.Should().BeEmpty();
    }
}
