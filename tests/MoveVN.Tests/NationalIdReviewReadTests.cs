using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class NationalIdReviewReadTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Detail_ReadsPlaintextAndEncryptedFields_WithoutChangingStoredData(int version)
    {
        await using var context = CreateContext();
        var encryption = CreateEncryption("review-test-key");
        const string image = "https://example.test/national-id.jpg";
        const string json = "{\"extracted\":{\"fullName\":\"NGƯỜI KIỂM THỬ\"}}";
        const string reason = "Hồ sơ cần kiểm tra.";
        var request = new VerificationRequest
        {
            Id = 211, UserId = 10, Type = "NationalId",
            FrontImageUrl = Protect(version, image),
            ExternalResultJson = version > 0 ? JsonSerializer.Serialize(Protect(version, json)) : json,
            DecisionReason = Protect(version, reason),
            RejectionReason = Protect(version, reason),
        };
        await SeedAsync(context, request);
        var storedImage = request.FrontImageUrl;
        var repository = new UserRepository(context, encryption);

        var detail = await repository.GetNationalIdVerificationDetailAsync(211);
        var (items, _) = await repository.GetNationalIdVerificationsPagedAsync(null, null, 1, 10);

        detail!.HasUnreadableData.Should().BeFalse();
        detail.FrontImageUrl.Should().Be("/api/documents/verifications/211/front");
        using var extracted = JsonDocument.Parse(detail.ExternalResultJson!);
        extracted.RootElement.GetProperty("extracted").GetProperty("fullName").GetString().Should().Be("NGƯỜI KIỂM THỬ");
        detail.DecisionReason.Should().Be(reason);
        detail.RejectionReason.Should().Be(reason);
        items.Single().DecisionReason.Should().Be(reason);
        context.ChangeTracker.Clear();
        (await context.VerificationRequests.SingleAsync()).FrontImageUrl.Should().Be(storedImage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Detail_FlagsUnreadableData_WithoutReturningCiphertext(bool wrongKey)
    {
        await using var context = CreateContext();
        var encryption = CreateEncryption("review-test-key");
        var stored = wrongKey
            ? CreateEncryption("different-key").Encrypt("sensitive value")!
            : "mvn2:unreadable-version";
        await SeedAsync(context, new VerificationRequest
        {
            Id = 211, UserId = 10, Type = "NationalId", FrontImageUrl = stored,
            ExternalResultJson = JsonSerializer.Serialize(stored), DecisionReason = stored, RejectionReason = stored,
        });
        var repository = new UserRepository(context, encryption);

        var detail = await repository.GetNationalIdVerificationDetailAsync(211);
        var (items, _) = await repository.GetNationalIdVerificationsPagedAsync(null, null, 1, 10);

        detail!.HasUnreadableData.Should().BeTrue();
        detail.FrontImageUrl.Should().BeNull();
        detail.ExternalResultJson.Should().BeNull();
        detail.DecisionReason.Should().BeNull();
        detail.RejectionReason.Should().BeNull();
        items.Single().DecisionReason.Should().BeNull();
        context.ChangeTracker.Clear();
        (await context.VerificationRequests.SingleAsync()).FrontImageUrl.Should().Be(stored);
    }

    private static AppDbContext CreateContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static AesEncryptionService CreateEncryption(string key) => new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["ENCRYPTION_KEY"] = key }).Build());

    // Fixture writer follows the document-security branch's v2 storage contract.
    private static string Protect(int version, string plain)
    {
        if (version == 0) return plain;
        if (version == 1) return CreateEncryption("review-test-key").Encrypt(plain)!;
        var context = Encoding.UTF8.GetBytes("MoveVN/field-encryption/v2");
        var key = HMACSHA256.HashData(Encoding.UTF8.GetBytes("review-test-key"), context);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var input = Encoding.UTF8.GetBytes(plain);
        var cipher = new byte[input.Length];
        var tag = new byte[16];
        using var gcm = new AesGcm(key, 16);
        gcm.Encrypt(nonce, input, cipher, tag, context);
        return "mvn2:" + Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
    }

    [Theory]
    [InlineData("mvn2:invalid-base64")]
    [InlineData("mvn2:AAAA")]
    public void Decrypt_RejectsMalformedV2(string stored)
    {
        Action decrypt = () => CreateEncryption("review-test-key").Decrypt(stored);
        decrypt.Should().Throw<Exception>().Where(ex => ex is FormatException || ex is CryptographicException);
    }

    [Fact]
    public void Decrypt_RejectsV2WithWrongKeyOrModifiedTag()
    {
        var stored = Protect(2, "Thông tin CCCD kiểm thử");
        Action wrongKey = () => CreateEncryption("different-key").Decrypt(stored);
        wrongKey.Should().Throw<CryptographicException>();
        var payload = Convert.FromBase64String(stored[5..]);
        payload[12] ^= 1;
        Action modifiedTag = () => CreateEncryption("review-test-key").Decrypt("mvn2:" + Convert.ToBase64String(payload));
        modifiedTag.Should().Throw<CryptographicException>();
    }

    private static async Task SeedAsync(AppDbContext context, VerificationRequest request)
    {
        context.Users.Add(new User { Id = 10, FullName = "NGƯỜI KIỂM THỬ", Email = "review@example.test" });
        context.VerificationRequests.Add(request);
        await context.SaveChangesAsync();
    }
}
