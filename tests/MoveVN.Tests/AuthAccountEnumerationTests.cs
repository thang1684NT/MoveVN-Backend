using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Auth.DTOs;
using MoveVN.Application.Modules.Auth.Services;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class AuthAccountEnumerationTests
{
    [Fact]
    public async Task Forgot_password_does_not_reveal_unknown_email()
    {
        await using var db = NewDb();
        var service = NewService(db);

        await service
            .Invoking(s => s.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "missing@example.com" }))
            .Should().NotThrowAsync();
    }

    [Fact]
    public async Task Resend_otp_does_not_reveal_unknown_email()
    {
        await using var db = NewDb();
        var service = NewService(db);

        await service
            .Invoking(s => s.ResendOtpAsync(new ResendOtpRequest { Email = "missing@example.com", Purpose = "Register" }))
            .Should().NotThrowAsync();
    }

    [Fact]
    public async Task Reset_password_returns_the_same_otp_error_for_unknown_email()
    {
        await using var db = NewDb();
        var service = NewService(db);

        var act = () => service.ResetPasswordAsync(new ResetPasswordRequest
        {
            Email = "missing@example.com",
            Otp = "123456",
            NewPassword = "Abc@12345",
            ConfirmPassword = "Abc@12345"
        });

        var exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.ErrorCode.Should().Be(ErrorCode.OTP_FAIL);
    }

    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    // Các đường xử lý email không tồn tại chỉ chạm userRepository, nên phần phụ thuộc
    // còn lại để null: nếu tương lai chúng bị dùng sớm, test sẽ fail ngay.
    private static AuthService NewService(AppDbContext db) => new(
        userRepository: new UserRepository(db, new PassthroughEncryption()),
        roleRepository: null!,
        refreshTokenService: null!,
        otpService: null!,
        passwordHasherService: null!,
        jwtTokenService: null!,
        tokenSessionService: null!,
        currentUserContext: null!,
        activityLogger: null!,
        unitOfWork: null!,
        mapper: null!,
        configuration: null!,
        googleAuthOptions: null!,
        logger: null!);

    private sealed class PassthroughEncryption : IEncryptionService
    {
        public string? Encrypt(string? plainText) => plainText;
        public string? Decrypt(string? cipherTextBase64) => cipherTextBase64;
    }
}
