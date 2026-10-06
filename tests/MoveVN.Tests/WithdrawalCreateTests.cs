using FluentAssertions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Withdrawals.DTOs;

namespace MoveVN.Tests;

public class WithdrawalCreateTests
{
    private static CreateWithdrawalRequest Request(decimal amount = 100000m) => new() { Amount = amount };

    [Fact]
    public async Task UTCID01_CreateWithdrawal_WithValidInput_FreezesWalletAndCreatesPendingRequest()
    {
        var fx = new WithdrawalFixture();
        var result = await fx.Service.CreateAsync(1, Request());
        result.Status.Should().Be("Pending");
        result.Amount.Should().Be(100000m);
        fx.Wallets.Wallets.Single().Balance.Should().Be(100000m);
        fx.Wallets.Transactions.Should().ContainSingle();
        fx.Withdrawals.Items.Should().ContainSingle();
        fx.UnitOfWork.SaveChangesCallCount.Should().Be(1);
    }

    [Fact]
    public async Task UTCID02_CreateWithdrawal_WithMinimumAmount5000_Succeeds()
    {
        var fx = new WithdrawalFixture();
        var result = await fx.Service.CreateAsync(1, Request(5000m));
        result.Amount.Should().Be(5000m);
    }

    [Fact]
    public async Task UTCID03_CreateWithdrawal_WithAmountBelowMinimum_ThrowsValidation()
    {
        var fx = new WithdrawalFixture();
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(1, Request(4999m)));
    }

    [Fact]
    public async Task UTCID04_CreateWithdrawal_WhenUserNotFound_ThrowsNotFound()
    {
        var fx = new WithdrawalFixture();
        fx.Users.User = null;
        await Assert.ThrowsAsync<NotFoundException>(() => fx.Service.CreateAsync(1, Request()));
    }

    [Fact]
    public async Task UTCID05_CreateWithdrawal_WhenOwnerProfileMissing_ThrowsValidation()
    {
        var fx = new WithdrawalFixture();
        fx.Users.OwnerProfile = null;
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(1, Request()));
    }

    [Fact]
    public async Task UTCID06_CreateWithdrawal_WhenBankAccountMissing_ThrowsValidation()
    {
        var fx = new WithdrawalFixture();
        fx.Users.OwnerProfile!.BankAccountNumber = "";
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(1, Request()));
    }

    [Fact]
    public async Task UTCID07_CreateWithdrawal_WhenPendingWithdrawalExists_ThrowsValidation()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Items.Add(WithdrawalFixture.Withdrawal("Pending"));
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(1, Request()));
    }

    [Fact]
    public async Task UTCID08_CreateWithdrawal_WhenApprovedWithdrawalExists_ThrowsValidation()
    {
        var fx = new WithdrawalFixture();
        fx.Withdrawals.Items.Add(WithdrawalFixture.Withdrawal("Approved"));
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(1, Request()));
    }

    [Fact]
    public async Task UTCID09_CreateWithdrawal_WhenWalletMissing_ThrowsValidation()
    {
        var fx = new WithdrawalFixture();
        fx.Wallets.Wallets.Clear();
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(1, Request()));
    }

    [Fact]
    public async Task UTCID10_CreateWithdrawal_WhenBalanceInsufficient_ThrowsValidation()
    {
        var fx = new WithdrawalFixture();
        fx.Wallets.Wallets.Single().Balance = 99999m;
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(1, Request()));
    }
}
