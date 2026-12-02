using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantConversationRegressionTests
{
    [Theory]
    [InlineData("Xe điện có thể tiết kiệm chi phí vận hành, tùy giá sạc và cách sử dụng.", true)]
    [InlineData("Nếu có bảo hiểm, liên hệ công ty bảo hiểm. Bạn có thể nhờ MoveVN hỗ trợ.", true)]
    [InlineData("MoveVN sẽ chi trả toàn bộ phí cứu hộ.", false)]
    [InlineData("Bạn được hoàn tiền cọc.", false)]
    [InlineData("Xe này cần bằng lái hạng B.", false)]
    public void General_advice_does_not_require_a_policy_article_but_commitments_do(string content, bool expected) =>
        AssistantEvidenceGuard.IsGeneralAdvice(content).Should().Be(expected);

    [Fact]
    public async Task New_incident_question_gets_advice_without_cms_or_old_search_questions()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var conversation = await f.Service().CreateAsync(1, default);
        var session = f.Session();
        var store = new ConversationContextStore(f.Db, session);
        var state = await store.LoadAsync(conversation.Id, 1, default);
        state.ActiveFilters["type"] = "Car";
        state.Memory.BlockedFields.Add(new("dates", "weekend", Guid.NewGuid()));
        state.Memory.PendingQuestion = "Bạn thuê ngày nào?";
        await store.SaveAsync(conversation.Id, 1, state, default);
        var paths = new List<string>();
        var client = Client(async request => {
            paths.Add(request.RequestUri!.AbsolutePath);
            if (request.RequestUri.AbsolutePath == "/assistant/plan")
                return Ok(new AssistantPlan("xe chết máy", []) { Intent = "GENERAL_ADVICE" });
            request.RequestUri.AbsolutePath.Should().Be("/assistant/complete");
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            body.RootElement.GetProperty("history").EnumerateArray().Last().GetProperty("content").GetString()
                .Should().Be("xe đang thuê bị chết máy thì làm sao?");
            return Ok(new AssistantCompletion("Bạn ưu tiên an toàn và liên hệ chủ xe hoặc cứu hộ. Xe đang có biểu hiện gì?", [], false));
        });
        var message = await f.Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "xe đang thuê bị chết máy thì làm sao?"), default);
        await new AssistantProcessor(f.Db, session, client, new PythonAssistantRetrievalClient(f.Db, client), f.Provider,
            f.Notifications, NullLogger<AssistantProcessor>.Instance, contextStore: store).ProcessMessageAsync(message.Id, default);
        var result = await f.Service().GetMessageAsync(conversation.Id, message.Id, 1, default);
        result.Status.Should().Be("Completed");
        result.Answer!.Content.Should().Contain("cứu hộ").And.NotContain("ngày cụ thể");
        paths.Should().Equal("/assistant/plan", "/assistant/complete");
        (await store.LoadAsync(conversation.Id, 1, default)).Memory.BlockedFields.Should().Contain(field => field.Field == "dates");
    }

    [Fact]
    public void Verification_is_bound_to_the_question_too()
    {
        AssistantSource source = new(1, 1, "Policy", "policy", "Cần CCCD.");
        var receipt = AssistantVerificationReceipt.Create("Cần CCCD.", [source], "Cần giấy tờ gì?");
        AssistantVerificationReceipt.Matches(receipt, "Cần CCCD.", [source], "Cần cọc không?").Should().BeFalse();
        AssistantVerificationReceipt.Matches(receipt, "Cần CCCD.", [source], "Cần giấy tờ gì?").Should().BeTrue();
    }

    [Fact]
    public void Paging_keeps_semantic_preference_across_an_intervening_policy_question()
    {
        var state = new ConversationState();
        AssistantSearchContext.Query(state, null, "tôi muốn kiếm xe đi tiết kiệm nhiên liệu");
        state.LastIntent = "POLICY_QUERY";
        state.ActiveFilters["page"] = 2;
        AssistantSearchContext.Query(state, null, "Xem thêm xe theo các điều kiện vừa tìm")
            .Should().Be("tôi muốn kiếm xe đi tiết kiệm nhiên liệu");
        state.ActiveFilters["page"]!.GetValue<int>().Should().Be(2);
    }

    [Fact]
    public async Task Source_changed_outside_the_excerpt_invalidates_a_cached_answer()
    {
        await using var f = await AssistantTestFixture.CreateAsync();
        var page = await f.Db.CmsPages.SingleAsync(p => p.Id == 1);
        var original = page.Content;
        AssistantSource source = new(page.Id, page.Version, page.Title, page.Slug, original) {
            ContentHash = MoveVN.Application.Modules.CmsPages.Services.CmsPolicyResolver.ContentHash(original) };
        (await AssistantSourceFreshness.CurrentAsync(f.Db, [source], default)).Should().BeTrue();
        page.Content += " Ngoại lệ mới.";
        await f.Db.SaveChangesAsync();
        (await AssistantSourceFreshness.CurrentAsync(f.Db, [source], default)).Should().BeFalse();
    }

    private static HttpResponseMessage Ok(object body)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body, options: AssistantService.Json) };
        response.Headers.Add("X-Assistant-Model-Calls", "1");
        return response;
    }
    private static HttpAssistantClient Client(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) => new(new Factory(handler),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["Assistant:BaseUrl"] = "https://ai.test.invalid", ["Assistant:ApiKey"] = "test-internal" }).Build());
    private sealed class Factory(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(handler));
    }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => handler(request);
    }
}
