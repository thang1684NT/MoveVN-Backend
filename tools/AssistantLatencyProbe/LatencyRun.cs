using System.Diagnostics;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.SupportTickets;
using MoveVN.Infrastructure.Services.Assistant;
using MoveVN.Tests;

public record ProbeRequest(string[] Messages, bool ReuseUnderstanding = true);

public static class LatencyRun
{
    public static async Task<IResult> Run(ProbeRequest request, IServiceScopeFactory realScopes, IConfiguration config, CancellationToken ct)
    {
        if (request.Messages.Length is < 1 or > 8) return Results.BadRequest();
        await using var realScope = realScopes.CreateAsyncScope();
        var real = realScope.ServiceProvider;
        var liveDb = real.GetRequiredService<AppDbContext>();
        var vehicles = real.GetRequiredService<IPublicVehicleService>();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var db = new AppDbContext(options);
        var memory = new MemoryAssistantDocuments();
        AssistantDocumentSession Session(AppDbContext context) => new(context, memory, NullLogger<AssistantDocumentSession>.Instance);
        db.Users.Add(new() { Id = 1, Email = "latency@example.invalid", FullName = "Latency probe", Status = "Active" });
        db.Roles.Add(new() { Id = 1, Name = "Customer" });
        db.UserRoles.Add(new() { UserId = 1, RoleId = 1 });
        db.FeatureFlags.Add(new() { FlagKey = AssistantRolloutService.V3Flag, IsEnabled = true });
        db.CmsPages.AddRange(await liveDb.CmsPages.AsNoTracking().Where(p => p.IsActive && p.Status == "PUBLISHED").ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        AssistantService Service() => new(db, Session(db), new NoScheduler(), new SupportTicketRepository(db));
        var conversation = await Service().CreateAsync(1, ct);
        var services = new ServiceCollection();
        services.AddScoped<AppDbContext>(_ => new(options));
        services.AddScoped<AssistantDocumentSession>(p => Session(p.GetRequiredService<AppDbContext>()));
        services.AddScoped<ToolRegistry>(p => new(p.GetRequiredService<AppDbContext>(), null!, vehicles, null!, null!,
            real.GetRequiredService<IAssistantRetrievalClient>(), null!));
        await using var provider = services.BuildServiceProvider();
        var measurements = new List<object>();
        foreach (var message in request.Messages)
        {
            var timings = new List<ProbeHttpTiming>();
            ProbeTimingHandler.Current.Value = timings;
            var total = Stopwatch.StartNew();
            var model = new MeasuredModel(real.GetRequiredService<IAssistantAgentClient>());
            try
            {
                var sent = await Service().SendAsync(conversation.Id, 1, new(Guid.NewGuid(), message), ct);
                var receipt = await db.AssistantOperationReceipts.SingleAsync(r => r.OperationId == sent.Id, ct);
                receipt.Variant = "v3";
                await db.SaveChangesAsync(ct);
                var docs = Session(db);
                var store = new ConversationContextStore(db, docs);
                var drafts = new BookingDraftService(db, docs, null!, null!, null!, null!, null!, config);
                var agent = new AgentOrchestrator(db, docs, model, store, drafts, provider.GetRequiredService<IServiceScopeFactory>());
                var processor = new AssistantProcessor(db, docs, real.GetRequiredService<IAssistantAiClient>(),
                    real.GetRequiredService<IAssistantRetrievalClient>(), null!,
                    DispatchProxy.Create<INotificationService, NotificationSink>(), NullLogger<AssistantProcessor>.Instance,
                    configuration: config, agent: new MeasuredAgent(agent, request.ReuseUnderstanding, model),
                    contextStore: store, nlu: real.GetRequiredService<AssistantNluClient>(), draftService: drafts);
                await processor.ProcessMessageAsync(sent.Id, ct);
                var response = await Service().GetMessageAsync(conversation.Id, sent.Id, 1, ct);
                var answer = response.Answer;
                var state = await new ConversationContextStore(db, Session(db)).LoadAsync(conversation.Id, 1, ct);
                measurements.Add(new { message, totalMs = total.ElapsedMilliseconds,
                    nluMs = timings.Where(t => t.Path.EndsWith("/understand")).Sum(t => t.Ms), model.Calls, model.PreparedSearch,
                    model.Steps, httpStages = timings, answer?.Content, answer?.ReasonCode, answer?.Outcome,
                    cards = answer?.Cards.Count ?? 0, filters = state.ActiveFilters,
                    state.FocusVehicleId, state.SlotEvidence, state.ShownVehicles,
                    answer?.ReplyLocale, sources = answer?.Sources,
                    toolResults = answer?.Cards.Select(result => new { result.Name, result.Data }),
                    status = response.Status == "Completed" ? "completed" : "error", response.ErrorCode });
            }
            catch (MoveVN.Application.Common.Exceptions.ValidationException)
            {
                measurements.Add(new { message, totalMs = total.ElapsedMilliseconds,
                    status = "rejected", errorCode = "VALIDATION_ERROR" });
            }
            catch (Exception ex)
            {
                measurements.Add(new { message, totalMs = total.ElapsedMilliseconds,
                    nluMs = timings.Where(t => t.Path.EndsWith("/understand")).Sum(t => t.Ms),
                    model.Calls, model.Steps, httpStages = timings, status = "error", error = ex is AssistantProviderException error ? error.Code : ex.GetType().Name });
            }
            finally { ProbeTimingHandler.Current.Value = null; }
        }
        return Results.Ok(new { mode = "full AssistantProcessor with live AI/catalog; conversation storage in memory; excludes worker queue/Mongo/Redis/client network", measurements });
    }

    private sealed class NoScheduler : IAssistantScheduler { public void WakeUp() { } }
    private sealed class MeasuredAgent(IAgentOrchestrator inner, bool reuse, MeasuredModel measurement) : IAgentOrchestrator
    {
        public Task<AssistantAnswer> RunAsync(Guid conversation, Guid message, long user, IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
        {
            if (!reuse && AssistantTurnExecution.Current is { } turn) turn.UnderstoodSearchMessageId = null;
            measurement.PreparedSearch = AssistantTurnExecution.Current?.UnderstoodSearchMessageId != null;
            return inner.RunAsync(conversation, message, user, history, ct);
        }
    }
    public class NotificationSink : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name == "CreateAsync"
            ? Task.FromResult<NotificationResponse>(null!) : throw new InvalidOperationException("Unexpected notification method");
    }
    private sealed class MeasuredModel(IAssistantAgentClient inner) : IAssistantAgentClient
    {
        public int Calls;
        public bool PreparedSearch;
        public List<object> Steps = [];
        public async Task<AgentStep> StepAsync(AgentStepRequest request, CancellationToken ct)
        {
            Calls++;
            var watch = Stopwatch.StartNew();
            try
            {
                var response = await inner.StepAsync(request, ct);
                if (response.Calls.Any(c => ToolRegistry.IsMutation(c.Name))) throw new InvalidOperationException("Probe permits read-only questions");
                Steps.Add(new { ms = watch.ElapsedMilliseconds, response.Type, response.Model, response.Tokens });
                return response;
            }
            catch (Exception ex) { Steps.Add(new { ms = watch.ElapsedMilliseconds, error = ex.GetType().Name }); throw; }
        }
    }
}
