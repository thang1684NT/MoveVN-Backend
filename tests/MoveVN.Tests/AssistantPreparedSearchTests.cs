using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.SupportTickets;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantPreparedSearchTests
{
    [Theory]
    [InlineData(false, 2, "empty")]
    [InlineData(true, 0, "empty")]
    [InlineData(true, 0, "matches")]
    [InlineData(true, 0, "failure")]
    [InlineData(true, 2, "mixed")]
    [InlineData(true, 2, "blocked_dates")]
    [InlineData(false, 3, "final_unavailable")]
    public async Task Current_understanding_uses_live_catalog_without_another_model_roundtrip(bool prepared, int expectedModelCalls, string mode)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var db = new AppDbContext(options);
        var memory = new MemoryAssistantDocuments();
        AssistantDocumentSession Session(AppDbContext context) => new(context, memory, NullLogger<AssistantDocumentSession>.Instance);
        db.Users.Add(new() { Id = 1, Email = "test@example.invalid", FullName = "Test", Status = "Active" });
        db.Roles.Add(new() { Id = 1, Name = "Customer" });
        db.UserRoles.Add(new() { UserId = 1, RoleId = 1 });
        db.FeatureFlags.Add(new() { FlagKey = AssistantRolloutService.V3Flag, IsEnabled = true });
        await db.SaveChangesAsync();
        var latest = mode == "mixed" ? "Tìm xe và cho biết cần giấy tờ gì?" : "Tìm xe";
        var service = new AssistantService(db, Session(db), new TestAssistantScheduler(), new SupportTicketRepository(db));
        var conversation = await service.CreateAsync(1, default);
        var sent = await service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), latest), default);
        var receipt = await db.AssistantOperationReceipts.SingleAsync(row => row.OperationId == sent.Id);
        receipt.Status = "Processing"; receipt.AttemptId = Guid.NewGuid();
        receipt.LeaseUntil = DateTime.UtcNow.AddMinutes(1); receipt.DeadlineAt = receipt.LeaseUntil;
        await db.SaveChangesAsync();
        using var turn = new AssistantTurnExecution(sent.Id, conversation.Id, 1, receipt.AttemptId.Value,
            receipt.TurnSequence, receipt.AcceptedAt, receipt.DeadlineAt.Value, receipt.StateVersion, null, receipt.RequiredProjectionSequence)
            { IsV3 = true, LatestMessage = latest };
        List<AssistantHistoryItem> history = [new("user", latest) { MessageId = sent.Id }];
        if (prepared) AssistantReadPlan.Observe(turn, history, JsonNode.Parse("""{"action":"SEARCH_CARS","confidence":0.99,"needs_clarification":false,"missing_required_information":[]}""")!.AsObject());
        var searchCalls = 0;
        var vehicles = System.Reflection.DispatchProxy.Create<IPublicVehicleService, AssistantSearchReuseTests.VehicleProxy>();
        ((AssistantSearchReuseTests.VehicleProxy)(object)vehicles).Handler = _ =>
        {
            searchCalls++;
            if (mode == "failure") throw new HttpRequestException("Catalog temporarily unavailable");
            return Task.FromResult(new PublicVehicleAiSearchResponse { Result = new() {
                Items = mode == "matches" ? [new() { Id = 12, BrandName = "Toyota", ModelName = "Xpander", SeatCount = 7,
                    PricePerDay = 800000, VehicleType = "Car", Year = 2024 }] : [], Page = 1, PageSize = 5 } });
        };
        var services = new ServiceCollection();
        services.AddScoped<AppDbContext>(_ => new(options));
        services.AddScoped<AssistantDocumentSession>(provider => Session(provider.GetRequiredService<AppDbContext>()));
        services.AddScoped<ToolRegistry>(provider => new(provider.GetRequiredService<AppDbContext>(), null!, vehicles, null!, null!, null!, null!));
        await using var provider = services.BuildServiceProvider();
        var documents = Session(db);
        var store = new ConversationContextStore(db, documents);
        if (mode == "blocked_dates")
        {
            var state = await store.LoadAsync(conversation.Id, 1, default);
            state.Memory.BlockedFields.Add(new("dates", "date", sent.Id));
            await store.SaveAsync(conversation.Id, 1, state, default);
        }
        var drafts = new BookingDraftService(db, documents, null!, null!, null!, null!, null!, new ConfigurationBuilder().Build());
        var model = new GroundedModel(mode == "final_unavailable");
        var agent = new AgentOrchestrator(db, documents, model, store, drafts,
            provider.GetRequiredService<IServiceScopeFactory>());
        var answer = await agent.RunAsync(conversation.Id, sent.Id, 1, history, default);
        Assert.Equal(expectedModelCalls, model.Calls);
        Assert.True(searchCalls == 1, JsonSerializer.Serialize(answer));
        if (mode == "failure")
        {
            Assert.Empty(answer.BusinessEvidence);
            Assert.Equal("partial", answer.Outcome);
            Assert.Equal("TOOL_LOOKUP_FAILED", answer.ReasonCode);
            Assert.DoesNotContain("không có xe", answer.Content, StringComparison.OrdinalIgnoreCase);
        }
        else Assert.Contains(answer.BusinessEvidence, evidence => evidence.Name == "vehicles.search");
        if (mode == "matches")
        {
            Assert.Single(((ConversationState)turn.StateContext!).ShownVehicles);
            Assert.DoesNotContain("800", answer.Content);
            Assert.DoesNotContain("còn trống", answer.Content);
            Assert.Equal("answered", answer.Outcome);
        }
        Assert.True(answer.PolicyVerified);
        if (mode == "final_unavailable")
        {
            Assert.Equal("partial", answer.Outcome);
            Assert.Equal("AI_FINAL_UNAVAILABLE", answer.ReasonCode);
        }
    }

    private sealed class GroundedModel(bool unavailable = false) : IAssistantAgentClient
    {
        public int Calls;
        public Task<AgentStep> StepAsync(AgentStepRequest request, CancellationToken ct)
        {
            Calls++;
            if (unavailable && request.Scratchpad.Count > 0) throw new AssistantProviderException("AI_PROVIDER_ERROR");
            return Task.FromResult(request.Scratchpad.Count == 0
                ? new AgentStep { Type = "tool_calls", Calls = [new("search", "vehicles.search", JsonSerializer.SerializeToElement(new { }))] }
                : new AgentStep { Type = "final", Content = "Bạn xem thông tin trong phần kết quả nhé." });
        }
    }
}
