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
        var source = new AssistantMessage { ConversationId = conversation.Id, Status = "Completed", CompletedAt = DateTime.UtcNow, ResultJson = JsonSerializer.Serialize(
            new AssistantAnswer("Cars", [], [new("vehicles.search", JsonSerializer.SerializeToElement(new { items = new[] { new { id = 1 } } }))], []), AgentJson.Options) };
        fixture.Documents.Add(source);
        await fixture.Documents.SaveChangesAsync(default);
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "hello") { Context = new(3) }, default));
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.SendAsync(other.Id, 1, new(Guid.NewGuid(), "hello") { Context = new(1, "assistant_card", source.Id) }, default));
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "hello") { Context = new(2, "assistant_card", source.Id) }, default));
        var accepted = await fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "hello") { Context = new(1, "assistant_card", source.Id) }, default);
        Assert.Equal("Queued", accepted.Status);
        Assert.Equal(new AssistantVehicleContext(1, "assistant_card", source.Id), accepted.Context);
        var history = await fixture.Service.HistoryAsync(conversation.Id, 1, false, 1, 50, default);
        Assert.Equal(accepted.Context, history.Items.Single(item => item.Role == "user" && item.RequestId == accepted.Id).Context);
    }

    [Fact]
    public async Task Failed_vehicle_read_retains_its_original_reference_for_retry_after_focus_changes()
    {
        await using var fixture = new ContextFixture();
        await fixture.SeedAsync();
        var conversation = await fixture.Service.CreateAsync(1, default);
        var request = await fixture.Service.SendAsync(conversation.Id, 1,
            new(Guid.NewGuid(), "Cho tôi biết thêm về xe này") { Context = new(2) }, default);
        var row = (await fixture.Documents.FindAsync<AssistantMessage>(message => message.Id == request.Id, default))!;
        row.Status = "Failed"; row.ErrorCode = "AI_PROCESSING_ERROR";
        await fixture.Documents.SaveChangesAsync(default);
        var store = new ConversationContextStore(fixture.Db, fixture.Documents);
        var state = await store.LoadAsync(conversation.Id, 1, default);
        state.FocusVehicleId = 1;
        await store.SaveAsync(conversation.Id, 1, state, default);
        var failed = await fixture.Service.GetMessageAsync(conversation.Id, request.Id, 1, default);
        var timeline = await fixture.Service.HistoryAsync(conversation.Id, 1, false, 1, 50, default);
        Assert.Equal(new AssistantVehicleContext(2), failed.Context);
        var original = timeline.Items.Single(item => item.Role == "user" && item.RequestId == request.Id);
        var retry = await fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), original.Content) { Context = original.Context }, default);
        Assert.Equal(2, retry.Context!.VehicleId);
    }

    [Theory]
    [InlineData("What are its features?", 1)]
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

    [Theory]
    [InlineData("v2")]
    [InlineData("v3")]
    public async Task Selected_vehicle_overview_uses_live_facts_in_both_variants(string variant)
    {
        await using var fixture = new ContextFixture();
        await fixture.SeedAsync();
        var conversation = await fixture.Service.CreateAsync(1, default);
        var row = (await fixture.Documents.FindAsync<AssistantConversation>(x => x.Id == conversation.Id, default))!;
        row.AssignedVariant = variant;
        await fixture.Documents.SaveChangesAsync(default);
        if (variant == "v3")
        {
            fixture.Db.FeatureFlags.Add(new() { FlagKey = AssistantRolloutService.V3Flag, IsEnabled = true, RolloutPercent = 100 });
            await fixture.Db.SaveChangesAsync();
        }
        var message = await fixture.Service.SendAsync(conversation.Id, 1,
            new(Guid.NewGuid(), "Cho tôi biết thêm về xe này") { UiLocale = "vi", Context = new(2) }, default);
        var ai = new ClarifyingClient();
        var tools = new OverviewTools();
        var store = new ConversationContextStore(fixture.Db, fixture.Documents);
        var processor = new AssistantProcessor(fixture.Db, fixture.Documents, ai, ai, tools,
            new FakeAssistantNotifications(), NullLogger<AssistantProcessor>.Instance, contextStore: store);
        await processor.ProcessMessageAsync(message.Id, default);
        var result = await fixture.Service.GetMessageAsync(conversation.Id, message.Id, 1, default);
        Assert.Equal("Completed", result.Status);
        Assert.Contains("Toyota Vios", result.Answer!.Content);
        Assert.Contains("Số chỗ: 5", result.Answer.Content);
        Assert.Equal(2, tools.VehicleId);
        Assert.Equal("VEHICLE_DETAIL", (await store.LoadAsync(conversation.Id, 1, default)).LastIntent);
    }

    [Theory]
    [InlineData("v2", "Lexus", "NX")]
    [InlineData("v2", "Honda", "City")]
    [InlineData("v2", "VinFast", "VF 9")]
    [InlineData("v3", "Toyota", "Vios")]
    [InlineData("v3", "BMW", "320i")]
    [InlineData("v3", "Honda", "Air Blade")]
    public async Task Overview_then_generic_and_named_booking_preserves_the_vehicle_and_asks_for_missing_dates(string variant, string brand, string model)
    {
        await using var fixture = new ContextFixture();
        await fixture.SeedAsync();
        (await fixture.Db.VehicleBrand.SingleAsync()).Name = brand;
        (await fixture.Db.VehicleModel.SingleAsync()).Name = model;
        if (variant == "v3") fixture.Db.FeatureFlags.Add(new() { FlagKey = AssistantRolloutService.V3Flag, IsEnabled = true, RolloutPercent = 100 });
        await fixture.Db.SaveChangesAsync();
        var conversation = await fixture.Service.CreateAsync(1, default);
        var row = (await fixture.Documents.FindAsync<AssistantConversation>(x => x.Id == conversation.Id, default))!;
        row.AssignedVariant = variant;
        await fixture.Documents.SaveChangesAsync(default);
        var ai = new ClarifyingClient();
        var tools = new OverviewTools(brand, model);
        var store = new ConversationContextStore(fixture.Db, fixture.Documents);
        var processor = new AssistantProcessor(fixture.Db, fixture.Documents, ai, ai, tools,
            new FakeAssistantNotifications(), NullLogger<AssistantProcessor>.Instance, contextStore: store);
        var overview = await fixture.Service.SendAsync(conversation.Id, 1,
            new(Guid.NewGuid(), "Cho tôi biết thêm về xe này") { Context = new(2) }, default);
        await processor.ProcessMessageAsync(overview.Id, default);
        AssistantRentalPeriod? period = null;
        foreach (var text in new[] { "đặt xe", $"tôi đặt chiếc {brand} {model} vào hôm nay", "trả ngày mai lúc 16h" })
        {
            var message = await fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), text) { UiLocale = "vi" }, default);
            await processor.ProcessMessageAsync(message.Id, default);
            var response = await fixture.Service.GetMessageAsync(conversation.Id, message.Id, 1, default);
            Assert.Equal("Completed", response.Status);
            Assert.Equal("BOOKING_DETAILS_REQUIRED", response.Answer!.ReasonCode);
            Assert.Contains($"{brand} {model}", response.Answer.Content);
            if (text == "đặt xe") Assert.Contains("Đặt xe nhanh", response.Answer.Content);
            Assert.DoesNotContain("chưa có đủ thông tin", response.Answer.Content);
            Assert.DoesNotContain("Gặp nhân viên", response.Answer.Content);
            Assert.Equal(2, (await store.LoadAsync(conversation.Id, 1, default)).FocusVehicleId);
            if (text.Contains("hôm nay")) Assert.Equal(message.CreatedAt.AddHours(7).ToString("yyyy-MM-dd"), response.Answer.RentalPeriod!.StartAt);
            if (text.StartsWith("trả"))
            {
                Assert.Equal(period!.StartAt, response.Answer.RentalPeriod!.StartAt);
                Assert.EndsWith("T16:00:00+07:00", response.Answer.RentalPeriod.EndAt);
                Assert.DoesNotContain("trả xe vào ngày", response.Answer.Content);
            }
            period = response.Answer.RentalPeriod;
        }
        Assert.Empty(fixture.Db.Bookings);
    }

    [Theory]
    [InlineData("v2")]
    [InlineData("v3")]
    public async Task Customer_short_clock_replies_finish_the_same_booking_schedule_across_workers(string variant)
    {
        await using var fixture = new ContextFixture();
        await fixture.SeedAsync();
        if (variant == "v3") fixture.Db.FeatureFlags.Add(new() { FlagKey = AssistantRolloutService.V3Flag, IsEnabled = true, RolloutPercent = 100 });
        await fixture.Db.SaveChangesAsync();
        var conversation = await fixture.Service.CreateAsync(1, default);
        var row = (await fixture.Documents.FindAsync<AssistantConversation>(x => x.Id == conversation.Id, default))!;
        row.AssignedVariant = variant;
        await fixture.Documents.SaveChangesAsync(default);
        // Keep the chosen noon in the future relative to the accepted turn. The
        // request deadline remains current, independent of this calendar anchor.
        var accepted = DateTime.SpecifyKind(DateTime.UtcNow.AddHours(7).Date.AddHours(-6), DateTimeKind.Utc);
        var today = accepted.AddHours(7).ToString("yyyy-MM-dd");
        var returning = accepted.AddHours(7).AddDays(2).ToString("yyyy-MM-dd");
        var texts = new[] { "đặt xe này", "nhận xe hôm này và trả vào 2 ngày tới", "12h đi", "12h lun", "12h" };
        for (var index = 0; index < texts.Length; index++)
        {
            var request = await fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), texts[index]) { UiLocale = "vi", Context = index == 0 ? new(2) : null }, default);
            (await fixture.Db.AssistantOperationReceipts.SingleAsync(receipt => receipt.OperationId == request.Id)).AcceptedAt = accepted;
            await fixture.Db.SaveChangesAsync();
            var ai = new ClarifyingClient();
            var store = new ConversationContextStore(fixture.Db, fixture.Documents);
            await new AssistantProcessor(fixture.Db, fixture.Documents, ai, ai, new OverviewTools("VinFast", "VF 5"),
                new FakeAssistantNotifications(), NullLogger<AssistantProcessor>.Instance, contextStore: store).ProcessMessageAsync(request.Id, default);
            var response = await fixture.Service.GetMessageAsync(conversation.Id, request.Id, 1, default);
            Assert.Equal("Completed", response.Status);
            if (index >= 1)
            {
                Assert.StartsWith(today, response.Answer!.RentalPeriod!.StartAt);
                Assert.StartsWith(returning, response.Answer.RentalPeriod.EndAt);
            }
            if (index is 1 or 2) Assert.Empty(response.Answer!.Cards);
            if (index >= 3)
            {
                Assert.Equal("BOOKING_READY", response.Answer!.ReasonCode);
                Assert.Equal(new AssistantRentalPeriod(today + "T12:00:00+07:00", returning + "T12:00:00+07:00"), response.Answer.RentalPeriod);
                Assert.DoesNotContain("lúc mấy giờ", response.Answer.Content);
                Assert.Equal("12:00", (await store.LoadAsync(conversation.Id, 1, default)).BookingProgress!.ReturnTime);
            }
        }
        Assert.Empty(fixture.Db.Bookings);
    }

    [Theory]
    [InlineData("v2")]
    [InlineData("v3")]
    public async Task Pasted_audi_flow_keeps_endpoint_clocks_and_edits_proposal_after_policy_detour(string variant)
    {
        await using var fixture = new ContextFixture(); await fixture.SeedAsync();
        if (variant == "v3") fixture.Db.FeatureFlags.Add(new() { FlagKey = AssistantRolloutService.V3Flag, IsEnabled = true, RolloutPercent = 100 });
        await fixture.Db.SaveChangesAsync();
        var conversation = await fixture.Service.CreateAsync(1, default);
        var row = (await fixture.Documents.FindAsync<AssistantConversation>(x => x.Id == conversation.Id, default))!;
        row.AssignedVariant = variant; await fixture.Documents.SaveChangesAsync(default);
        var accepted = DateTime.SpecifyKind(DateTime.UtcNow.AddHours(7).Date.AddHours(-6), DateTimeKind.Utc);
        var steps = new[] { "tôi muốn đặt hôm nay lun", "lấy xe vào 12h trưa và trả xe vào 2 ngày tới", "nhận xe vào lúc 12h", "12h",
            "nhận xe cần mang giấy tờ gì", "đổi ngày thuê qua ngày mai được không", "giữ 2 ngày" };
        for (var index = 0; index < steps.Length; index++)
        {
            var request = await fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), steps[index]) { UiLocale = "vi", Context = index == 0 ? new(2) : null }, default);
            (await fixture.Db.AssistantOperationReceipts.SingleAsync(receipt => receipt.OperationId == request.Id)).AcceptedAt = accepted;
            await fixture.Db.SaveChangesAsync();
            var ai = new ClarifyingClient(); var store = new ConversationContextStore(fixture.Db, fixture.Documents);
            await new AssistantProcessor(fixture.Db, fixture.Documents, ai, ai, new OverviewTools("Audi", "Q5"), new FakeAssistantNotifications(),
                NullLogger<AssistantProcessor>.Instance, contextStore: store).ProcessMessageAsync(request.Id, default);
            var response = await fixture.Service.GetMessageAsync(conversation.Id, request.Id, 1, default);
            Assert.Equal("Completed", response.Status);
            var state = await store.LoadAsync(conversation.Id, 1, default);
            Assert.Equal(2, state.FocusVehicleId);
            if (index is 1 or 2)
            { Assert.Equal("12:00", state.BookingProgress!.PickupTime); Assert.Null(state.BookingProgress.ReturnTime); }
            if (index == 4) Assert.Equal("12:00", state.BookingProgress!.ReturnTime);
            if (index == 5)
            {
                // A pickup edit changes only pickup. The semantic planner may
                // subsequently apply an explicit request to keep the duration.
                Assert.Null(state.BookingProgress!.Issue);
                Assert.Equal(accepted.AddHours(7).AddDays(1).ToString("yyyy-MM-dd"), state.BookingProgress.PickupDate);
                Assert.Equal(accepted.AddHours(7).AddDays(2).ToString("yyyy-MM-dd"), state.BookingProgress.ReturnDate);
            }
            if (index == 6)
            {
                Assert.Equal("BOOKING_READY", response.Answer!.ReasonCode);
                Assert.Equal(accepted.AddHours(7).AddDays(3).ToString("yyyy-MM-dd"), state.BookingProgress!.ReturnDate);
                Assert.Equal("12:00", state.BookingProgress.PickupTime); Assert.Equal("12:00", state.BookingProgress.ReturnTime);
            }
        }
        Assert.Empty(fixture.Db.Bookings);
    }

    [Fact]
    public async Task Selected_vehicle_survives_new_workers_policy_detours_pages_and_history_until_explicitly_changed()
    {
        await using var fixture = new ContextFixture(); await fixture.SeedAsync();
        var conversation = await fixture.Service.CreateAsync(1, default);
        var source = new AssistantMessage { ConversationId = conversation.Id, Status = "Completed", CompletedAt = DateTime.UtcNow,
            ResultJson = JsonSerializer.Serialize(new AssistantAnswer("Cars", [], [new("vehicles.search", JsonSerializer.SerializeToElement(new { items = new[] { new { id = 1 }, new { id = 2 } } }))], []), AgentJson.Options) };
        fixture.Documents.Add(source); await fixture.Documents.SaveChangesAsync(default);
        var steps = new (string Text, AssistantVehicleContext? Context, long? Expected)[] {
            ("Cho tôi biết thêm về xe này", new(2, "assistant_card", source.Id), 2),
            ("hồ sơ cần chuẩn bị gồm những gì vậy", new(1), 2),
            ("tôi vẫn đang hỏi chiếc đó nhé", null, 2),
            ("Cho tôi biết thêm về xe này", new(1, "assistant_card", source.Id), 1),
            ("Bỏ chọn xe", null, null),
            ("bạn tư vấn thêm giúp tôi", new(2), null)
        };
        foreach (var step in steps)
        {
            var request = await fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), step.Text) { Context = step.Context }, default);
            var ai = new SelectionAwareClient(step.Expected);
            var store = new ConversationContextStore(fixture.Db, fixture.Documents);
            await new AssistantProcessor(fixture.Db, fixture.Documents, ai, ai, new OverviewTools(), new FakeAssistantNotifications(),
                NullLogger<AssistantProcessor>.Instance, contextStore: store).ProcessMessageAsync(request.Id, default);
            var response = await fixture.Service.GetMessageAsync(conversation.Id, request.Id, 1, default);
            Assert.Equal("Completed", response.Status);
            Assert.Equal(step.Expected, response.Answer!.SelectedVehicle?.Id);
            Assert.Equal(step.Expected, (await store.LoadAsync(conversation.Id, 1, default)).SelectedVehicle?.Id);
            var history = await fixture.Service.HistoryAsync(conversation.Id, 1, false, 1, 50, default);
            Assert.Equal(step.Expected, history.Items.Single(item => item.Role == "assistant" && item.RequestId == request.Id).Answer!.SelectedVehicle?.Id);
            var social = await fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "hello"), default);
            Assert.Equal("Completed", social.Status);
            Assert.Equal(step.Expected, social.Answer!.SelectedVehicle?.Id);
        }
        var greeting = await fixture.Service.SendAsync(conversation.Id, 1, new(Guid.NewGuid(), "xin chào"), default);
        Assert.Equal("Completed", greeting.Status); Assert.Null(greeting.Answer!.SelectedVehicle);
        var another = await fixture.Service.CreateAsync(1, default);
        Assert.Null((await new ConversationContextStore(fixture.Db, fixture.Documents).LoadAsync(another.Id, 1, default)).SelectedVehicle);
        Assert.Empty(fixture.Db.Bookings);
    }

    private sealed class SelectionAwareClient(long? expected) : IAssistantAiClient, IAssistantRetrievalClient
    {
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
        {
            Assert.Equal(expected, (AssistantTurnExecution.Current!.StateContext as ConversationState)!.SelectedVehicle?.Id);
            return Task.FromResult(new AssistantPlan("clarification", []) { Intent = "CLARIFICATION" });
        }
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct) => Task.FromResult(new AssistantCompletion("Bạn muốn tìm hiểu thêm điều gì?", [], false));
        public Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query, CancellationToken ct) => Task.FromResult<IReadOnlyList<AssistantRetrievalHit>>([]);
    }

    private sealed class OverviewTools(string brand = "Toyota", string model = "Vios") : IAssistantTools
    {
        public long VehicleId { get; private set; }
        public Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct)
        {
            Assert.Equal("vehicles.detail", call.Name);
            VehicleId = call.Arguments.GetProperty("id").GetInt64();
            return Task.FromResult(new AssistantToolResult(call.Name, JsonSerializer.SerializeToElement(
                new { id = VehicleId, brandName = brand, modelName = model, seatCount = 5, pricePerDay = 700000 })));
        }
    }

    private sealed class ClarifyingClient : IAssistantAiClient, IAssistantRetrievalClient
    {
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
        {
            // Script the model boundary; date interpretation is no longer done
            // by a hidden regex shortcut in AssistantProcessor.
            var text = history[^1].Content;
            var turn = AssistantTurnExecution.Current!;
            var state = (ConversationState)turn.StateContext!;
            var today = DateOnly.FromDateTime(turn.AcceptedAt.AddHours(7));
            var slots = new Dictionary<string, string>();
            var booking = true;
            if (text is "đặt xe" or "đặt xe này") { }
            else if (text == "tôi muốn đặt hôm nay lun" || text.StartsWith("tôi đặt chiếc ", StringComparison.Ordinal)) slots["pickupDate"] = today.ToString("yyyy-MM-dd");
            else if (text == "trả ngày mai lúc 16h") { slots["returnDate"] = today.AddDays(1).ToString("yyyy-MM-dd"); slots["returnTime"] = "16:00"; }
            else if (text == "nhận xe hôm này và trả vào 2 ngày tới") { slots["pickupDate"] = today.ToString("yyyy-MM-dd"); slots["returnDate"] = today.AddDays(2).ToString("yyyy-MM-dd"); }
            else if (text == "lấy xe vào 12h trưa và trả xe vào 2 ngày tới") { slots["pickupTime"] = "12:00"; slots["returnDate"] = today.AddDays(2).ToString("yyyy-MM-dd"); }
            else if (text == "nhận xe vào lúc 12h") slots["pickupTime"] = "12:00";
            else if (text is "12h" or "12h đi" or "12h lun") slots[state.BookingProgress?.PickupTime == null ? "pickupTime" : "returnTime"] = "12:00";
            else if (text == "đổi ngày thuê qua ngày mai được không") slots["pickupDate"] = today.AddDays(1).ToString("yyyy-MM-dd");
            else if (text == "giữ 2 ngày") slots["returnDate"] = DateOnly.Parse(state.BookingProgress!.PickupDate!).AddDays(2).ToString("yyyy-MM-dd");
            else booking = false;
            return Task.FromResult(booking ? new AssistantPlan(text, [new("vehicles.detail", JsonSerializer.SerializeToElement(new { id = state.FocusVehicleId }))]) {
                Intent = "BOOKING_REQUEST", RentalUpdate = JsonSerializer.SerializeToElement(slots.ToDictionary(slot => slot.Key,
                    slot => new { value = slot.Value, evidence = text })) }
                : new AssistantPlan("clarification", []) { Intent = "CLARIFICATION" });
        }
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
