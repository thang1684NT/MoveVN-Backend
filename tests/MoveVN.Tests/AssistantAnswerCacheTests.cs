using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantAnswerCacheTests
{
    private static AssistantAnswer Answer(string content = "Chính sách huỷ chuyến: báo trước 24 giờ.") =>
        new(content, [new(1, 1, "Rental policy", "rental-policy", "Bring a valid driving license.")], [], []) { Outcome = "answered" };

    private static AssistantAnswerCache Cache(IAssistantDocuments documents, params (string Key, string Value)[] settings) =>
        new(UnusedContext(), documents, new ConfigurationBuilder().AddInMemoryCollection(
            settings.ToDictionary(x => x.Key, x => x.Value)).Build());

    private static MongoDbContext UnusedContext() => new(Options.Create(new MongoDbSettings
    {
        ConnectionString = "mongodb://localhost:1", DatabaseName = "unused"
    }));

    [Fact]
    public void Key_folds_normalizes_and_scopes_by_locale()
    {
        AssistantAnswerCache.Key(" Huỷ chuyến có mất phí không? ", "vi")
            .Should().Be(AssistantAnswerCache.Key("huỷ chuyến có mất phí không?", "vi"));
        AssistantAnswerCache.Key("Huỷ chuyến có mất phí không?", "vi")
            .Should().NotBe(AssistantAnswerCache.Key("Huỷ chuyến có mất phí không?", "en"));
    }

    [Fact]
    public void Discovery_questions_do_not_reuse_guide_answers_cached_before_the_routing_fix()
    {
        const string question = "tôi muốn thuê xe đi trong đô thị nhỏ";
        var previousKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes("vehicle-advice-v3\nvi\n" + AssistantInputPolicy.Fold(AssistantInputPolicy.Normalize(question)))));
        AssistantAnswerCache.Key(question, "vi").Should().NotBe(previousKey);
    }

    [Fact]
    public async Task Answers_from_the_old_guide_contract_are_not_reused()
    {
        const string question = "hướng dẫn tôi quy trình thuê xe";
        var oldKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes("vi\n" + AssistantInputPolicy.Fold(AssistantInputPolicy.Normalize(question)))));
        var documents = new MemoryAssistantDocuments();
        await documents.ApplyAsync(0, [MongoAssistantDocuments.Change(new AssistantAnswerCacheEntry {
            Id = Guid.NewGuid(), Key = oldKey, Locale = "vi", CreatedAt = DateTime.UtcNow,
            AnswerJson = JsonSerializer.Serialize(Answer("Bạn xem các xe bên dưới nhé."), AssistantService.Json) })], default);
        (await Cache(documents).GetAsync(question, "vi", default)).Should().BeNull();
    }

    [Fact]
    public async Task Get_returns_the_stored_answer_with_its_verified_flag()
    {
        var documents = new MemoryAssistantDocuments();
        var answer = Answer();
        await documents.ApplyAsync(0, [MongoAssistantDocuments.Change(new AssistantAnswerCacheEntry
        {
            Id = Guid.NewGuid(), Key = AssistantAnswerCache.Key("Huỷ chuyến có mất phí không?", "vi"), Locale = "vi",
            AnswerJson = JsonSerializer.Serialize(answer, AssistantService.Json),
            CreatedAt = DateTime.UtcNow
        })], default);
        var hit = await Cache(documents).GetAsync("huỷ chuyến có mất phí không?", "vi", default);
        hit.Should().NotBeNull();
        hit!.Content.Should().Be(answer.Content);
        hit.Sources.Should().ContainSingle().Which.Id.Should().Be(1);
        hit.PolicyVerified.Should().BeTrue();
        (await Cache(documents).GetAsync("Đổi lịch mất phí không?", "vi", default)).Should().BeNull();
    }

    [Fact]
    public async Task Expired_or_disabled_cache_never_serves()
    {
        var documents = new MemoryAssistantDocuments();
        await documents.ApplyAsync(0, [MongoAssistantDocuments.Change(new AssistantAnswerCacheEntry
        {
            Id = Guid.NewGuid(), Key = AssistantAnswerCache.Key("Huỷ chuyến có mất phí không?", "vi"), Locale = "vi",
            AnswerJson = JsonSerializer.Serialize(Answer(), AssistantService.Json),
            CreatedAt = DateTime.UtcNow.AddHours(-25)
        })], default);
        (await Cache(documents).GetAsync("Huỷ chuyến có mất phí không?", "vi", default)).Should().BeNull();
        (await Cache(documents, ("Assistant:AnswerCache:Enabled", "false"))
            .GetAsync("Huỷ chuyến có mất phí không?", "vi", default)).Should().BeNull();
    }

    [AssistantPostgresFact]
    public async Task Mongo_roundtrip_upserts_one_entry_per_key_and_serves_repeats()
    {
        var database = "assistant_cache_" + Guid.NewGuid().ToString("N")[..8];
        var context = new MongoDbContext(Options.Create(new MongoDbSettings
        {
            ConnectionString = Environment.GetEnvironmentVariable("ASSISTANT_TEST_MONGO")!,
            DatabaseName = database
        }));
        try
        {
            var documents = new MongoAssistantDocuments(context);
            var cache = new AssistantAnswerCache(context, documents);
            await cache.PutAsync("Huỷ chuyến có mất phí không?", "vi", Answer(), default);
            await cache.PutAsync("Huỷ chuyến có mất phí không?", "vi", Answer("Chính sách mới: báo trước 12 giờ."), default);
            (await documents.ReadAsync<AssistantAnswerCacheEntry>(x => true, default)).Should().ContainSingle();
            var hit = await cache.GetAsync("huỷ chuyến có mất phí không?", "vi", default);
            hit!.Content.Should().Be("Chính sách mới: báo trước 12 giờ.");
            hit.PolicyVerified.Should().BeTrue();
            (await cache.GetAsync("Đổi lịch mất phí không?", "vi", default)).Should().BeNull();
        }
        finally { await context.Database.Client.DropDatabaseAsync(database); }
    }
}
