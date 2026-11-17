using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.SupportTickets;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantVehicleContextTests
{
    [Theory]
    [InlineData("unknown")]
    [InlineData("missing_source")]
    [InlineData("negative_id")]
    public void Public_context_shape_rejects_untrusted_fields(string invalid)
    {
        var context = invalid switch { "unknown" => new AssistantVehicleContext(1, "anything"), "missing_source" => new(1, "assistant_card"), _ => new(-1) };
        Assert.False(new SendAssistantMessageValidator().Validate(new SendAssistantMessageRequest(Guid.NewGuid(), "hello") { Context = context }).IsValid);
    }

    [Fact]
    public async Task Card_context_requires_visible_vehicle_and_provenance_in_same_conversation()
    {
        await using var fixture = new ContextFixture();
        await fixture.SeedAsync();
        var conversation = await fixture.Service.CreateAsync(1, default);
        var other = await fixture.Service.CreateAsync(1, default);
        var source = new AssistantMessage { ConversationId = conversation.Id, Status = "Completed", ResultJson = JsonSerializer.Serialize(
            new AssistantAnswer("Cars", [], [new("vehicles.search", JsonSerializer.SerializeToElement(new { items = new[] { new { id = 1 } } }))], []), AgentJson.Options) };
        fixture.Documents.Add(source);
        await fixture.Documents.SaveChangesAsync(default);
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "hello") { Context = new(3) }, default));
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.SendAsync(other.Id, 1, new(Guid.NewGuid(), "hello") { Context = new(1, "assistant_card", source.Id) }, default));
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "hello") { Context = new(2, "assistant_card", source.Id) }, default));
        var accepted = await fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "hello") { Context = new(1, "assistant_card", source.Id) }, default);
        Assert.Equal("Queued", accepted.Status);
    }

    [Theory]
    [InlineData("What are its features?", 2)]
    [InlineData("Show that car again", 1)]
    [InlineData("The Toyota Vios please", 1)]
    [InlineData("The second car please", 1)]
    public async Task Page_context_cannot_override_explicit_conversation_references(string text, long expected)
    {
        await using var fixture = new ContextFixture();
        await fixture.SeedAsync();
        var conversation = await fixture.Service.CreateAsync(1, default);
        var store = new ConversationContextStore(fixture.Db, fixture.Documents);
        var state = await store.LoadAsync(conversation.Id, 1, default);
        state.FocusVehicleId = 1;
        state.ShownVehicles = [new(1, 1, 700000, "Toyota Vios")];
        state.Memory.PendingQuestion = "What pickup time would you prefer?";
        await store.SaveAsync(conversation.Id, 1, state, default);
        var message = await fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), text) { UiLocale = "en", Context = new(2) }, default);
        var ai = new ClarifyingClient();
        var processor = new AssistantProcessor(fixture.Db, fixture.Documents, ai, ai, new FakeAssistantProvider(), new FakeAssistantNotifications(), NullLogger<AssistantProcessor>.Instance,
            contextStore: store);
        await processor.ProcessMessageAsync(message.Id, default);
        var after = await store.LoadAsync(conversation.Id, 1, default);
        Assert.Equal(expected, after.FocusVehicleId);
        Assert.Equal("en", after.ReplyLocale);
        Assert.Equal("Which rental dates would you prefer?", after.Memory.PendingQuestion);
        Assert.Equal(message.Id, after.Memory.SourceMessageId);
        Assert.Equal("CLARIFICATION", after.Memory.Topic);
        Assert.Equal("Completed", (await fixture.Service.GetMessageAsync(conversation.Id, message.Id, 1, default)).Status);
    }

    private sealed class ClarifyingClient : IAssistantAiClient, IAssistantRetrievalClient
    {
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct) => Task.FromResult(new AssistantPlan("", []) { Intent = "CLARIFICATION" });
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct) => Task.FromResult(new AssistantCompletion("Which rental dates would you prefer?", [], false));
        public Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query, CancellationToken ct) => Task.FromResult<IReadOnlyList<AssistantRetrievalHit>>([]);
    }
    private sealed class ContextFixture : IAsyncDisposable
    {
        public AppDbContext Db { get; } = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        public AssistantDocumentSession Documents { get; }
        public AssistantService Service { get; }
        public ContextFixture()
        {
            Documents = new(Db, new MemoryAssistantDocuments(), NullLogger<AssistantDocumentSession>.Instance);
            Service = new(Db, Documents, new TestAssistantScheduler(), new SupportTicketRepository(Db));
        }
        public async Task SeedAsync()
        {
            Db.Users.Add(new() { Id = 1, Email = "context@test.invalid", FullName = "Context", Status = "Active" });
            Db.VehicleBrand.Add(new() { Id = 1, Name = "Toyota", VehicleType = "Car" });
            Db.VehicleModel.Add(new() { Id = 1, Name = "Vios", BrandId = 1 });
            Db.Vehicles.AddRange(Enumerable.Range(1, 3).Select(id => new Vehicle { Id = id, BrandId = 1, ModelId = 1, OwnerId = 1, VehicleType = "Car", Status = id == 3 ? "Hidden" : "Approved", PricePerDay = 700000 }));
            await Db.SaveChangesAsync();
        }
        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
}
