using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Services;
using Xunit;

namespace MoveVN.Tests;

public class OtpServiceTests
{
    private sealed class FakePasswordHasher : IPasswordHasherService
    {
        public string Hash(string value) => $"h:{value}";
        public bool Verify(string hash, string value) => hash == $"h:{value}";
        public string Sha256(string value) => value;
    }

    private sealed class CapturingEmailSender : IEmailSender
    {
        public string? LastOtp { get; private set; }

        public Task SendOtpAsync(string email, string otp, string purpose, CancellationToken cancellationToken = default)
        {
            LastOtp = otp;
            return Task.CompletedTask;
        }

        public Task SendDepositRequestAsync(string email, string customerName, string bookingCode, string vehicleName, decimal depositAmount, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SendNotificationAsync(string email, string recipientName, string title, string body, CancellationToken cancellationToken = default, string? emailType = null) => Task.CompletedTask;
        public Task SendBroadcastAsync(string email, string recipientName, string title, string body, long emailAccountId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoOtpHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private sealed class EmptyConfiguration : IConfiguration
    {
        public string? this[string key]
        {
            get => null;
            set { }
        }

        public IEnumerable<IConfigurationSection> GetChildren() => [];
        public IChangeToken GetReloadToken() => throw new NotImplementedException();
        public IConfigurationSection GetSection(string key) => throw new NotImplementedException();
    }

    private static (OtpService Service, CapturingEmailSender Email) CreateService(string dbName, AppDbContext context)
    {
        var email = new CapturingEmailSender();
        var service = new OtpService(
            new OtpCodeRepository(context),
            new FakePasswordHasher(),
            email,
            new NoOtpHttpClientFactory(),
            new EmptyConfiguration());
        return (service, email);
    }

    private static AppDbContext CreateContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task FailedAttempts_ArePersisted_AcrossScopes()
    {
        const string db = "otp-attempts-persist";
        await using (var createCtx = CreateContext(db))
        {
            var (createService, email) = CreateService(db, createCtx);
            await createService.CreateOtpAsync("a@example.com", OtpPurpose.ContractView, 1, null);
            var firstFail = async () => await createService.VerifyOtpAsync("a@example.com", "000001", OtpPurpose.ContractView);
            (await firstFail.Should().ThrowAsync<AppException>()).Which.ErrorCode.Code.Should().Be(ErrorCode.OTP_FAIL.Code);
        }

        // Scope mới, DB dùng chung: bộ đếm attempt phải còn nguyên (không bị reset).
        await using (var verifyCtx = CreateContext(db))
        {
            var (verifyService, _) = CreateService(db, verifyCtx);

            // Scope1 đã thử sai 1 lần (attempts=1). Thêm 4 lần sai nữa → attempts=5 → lần tiếp theo phải OTP_LOCKED.
            for (var i = 0; i < 4; i++)
            {
                var act = async () => await verifyService.VerifyOtpAsync("a@example.com", "000002", OtpPurpose.ContractView);
                (await act.Should().ThrowAsync<AppException>()).Which.ErrorCode.Code.Should().Be(ErrorCode.OTP_FAIL.Code);
            }

            var locked = async () => await verifyService.VerifyOtpAsync("a@example.com", "000003", OtpPurpose.ContractView);
            (await locked.Should().ThrowAsync<AppException>()).Which.ErrorCode.Code.Should().Be(ErrorCode.OTP_LOCKED.Code);
        }
    }

    [Fact]
    public async Task CorrectOtp_MarksUsed_AcrossScopes()
    {
        const string db = "otp-used-persist";
        string? sentOtp;
        await using (var createCtx = CreateContext(db))
        {
            var (createService, email) = CreateService(db, createCtx);
            await createService.CreateOtpAsync("b@example.com", OtpPurpose.ContractSign, 2, null);
            sentOtp = email.LastOtp;
        }

        sentOtp.Should().NotBeNullOrWhiteSpace();

        await using (var verifyCtx = CreateContext(db))
        {
            var (verifyService, _) = CreateService(db, verifyCtx);
            await verifyService.VerifyOtpAsync("b@example.com", sentOtp!, OtpPurpose.ContractSign);

            var reuse = async () => await verifyService.VerifyOtpAsync("b@example.com", sentOtp!, OtpPurpose.ContractSign);
            (await reuse.Should().ThrowAsync<AppException>()).Which.ErrorCode.Code.Should().Be(ErrorCode.OTP_ALREADY_USED.Code);
        }
    }
}