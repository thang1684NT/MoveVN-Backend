using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using MoveVN.Infrastructure.Persistence.Mongo;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantAgentTests
{
    [Fact]
    public void Registry_has_no_booking_payment_or_cancellation_execution_tool()
    {
        var tools = ToolRegistry.Schemas("Customer").Select(x => x.Name).ToList();
        tools.Should().Contain(["booking.draft.prepare", "booking.cancel.propose"]);
        tools.Should().NotContain(["booking.create", "bookings.cancel", "payments.create", "actions.confirm"]);
        ToolRegistry.Schemas("Provider").Should().NotContain(x => ToolRegistry.IsMutation(x.Name));
    }

    [Theory]
    [InlineData("{\"province\":\"Đà Nẵng\",\"userId\":3}")]
    [InlineData("{\"priceTo\":-1}")]
    [InlineData("{\"priceTo\":\"cheap\"}")]
    [InlineData("{\"seatsMin\":0}")]
    [InlineData("{\"type\":\"sql\"}")]
    [InlineData("{\"type\":\"Motorbike\"}")]
    [InlineData("{\"startAt\":\"2027-10-01T08:00:00\"}")]
    [InlineData("{\"province\":\"A\",\"province\":\"B\"}")]
    public void Tool_arguments_reject_identity_injection_wrong_types_and_timezone_free_dates(string json)
    {
        var action = () => ToolRegistry.Validate(JsonDocument.Parse(json).RootElement, ToolRegistry.Schemas("Customer").First().Parameters);
        action.Should().Throw<ValidationException>();
    }

    [Fact]
    public void Refinement_keeps_hard_filters_and_clears_location_detail_when_province_changes()
    {
        var previous = JsonNode.Parse("""{"province":"Đà Nẵng","district":"Hải Châu","seatsMin":7,"priceTo":2000000,"startAt":"2027-10-01T08:00:00+07:00","endAt":"2027-10-03T08:00:00+07:00"}""")!.AsObject();
        var refined = ToolRegistry.MergeFilters(previous, JsonNode.Parse("""{"priceTo":1600000}""")!.AsObject());
        refined["province"]!.ToString().Should().Be("Đà Nẵng");
        refined["seatsMin"]!.GetValue<int>().Should().Be(7);
        refined["type"]!.ToString().Should().Be("Car");
        refined["startAt"]!.ToString().Should().Be(previous["startAt"]!.ToString());
        var moved = ToolRegistry.MergeFilters(previous, JsonNode.Parse("""{"province":"Quảng Nam"}""")!.AsObject());
        moved.ContainsKey("district").Should().BeFalse();
        previous["district"]!.ToString().Should().Be("Hải Châu");
    }

    [Fact]
    public void Grounding_strips_unknown_placeholders_and_unbacked_numeric_sentences()
    {
        var facts = new Dictionary<string, string> { ["quote.total"] = "500.000 ₫" };
        var valid = GroundingRenderer.Render("Tổng: {{quote.total}}.", facts);
        valid.Content.Should().Contain("500.000 ₫"); valid.Rejected.Should().BeFalse();
        var invalid = GroundingRenderer.Render("Tổng 99 triệu. Giá {{quote.invented}}.", facts);
        invalid.Rejected.Should().BeTrue(); invalid.Content.Should().NotContain("99").And.NotContain("invented");
    }

    [Fact]
    public void Quote_hash_ignores_cache_id_and_expiry_but_binds_money_dates_and_vehicle()
    {
        var now = DateTimeOffset.UtcNow.AddDays(1);
        var quote = new AssistantQuote("q1", 12, now, now.AddDays(2), 1000, 0, 0, 1000, 200, 0, 0, now.UtcDateTime);
        BookingDraftService.QuoteHash(quote).Should().Be(BookingDraftService.QuoteHash(quote with { QuoteId = "q2", ExpiresAt = now.AddMinutes(1).UtcDateTime }));
        BookingDraftService.QuoteHash(quote).Should().NotBe(BookingDraftService.QuoteHash(quote with { Total = 1001 }));
        BookingDraftService.QuoteHash(quote).Should().NotBe(BookingDraftService.QuoteHash(quote with { VehicleId = 13 }));
    }

    [Fact]
    public async Task Draft_prepare_never_creates_booking_and_confirmation_is_replayed_once()
    {
        await using var f = await Fixture.Create();
        var prepared = await f.Prepare();
        f.Created.Should().Be(0);
        prepared.Status.Should().Be("AwaitingConfirm"); prepared.ConfirmToken.Should().HaveLength(64);
        f.Db.AssistantConfirmations.Single().TokenHash.Should().NotBe(prepared.ConfirmToken);
        var first = await f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        var second = await f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        f.Created.Should().Be(1); first.BookingId.Should().Be(second.BookingId);
        first.Status.Should().Be("PaymentPending");
    }

    [Fact]
    public async Task Price_changes_require_new_token_and_explicit_acceptance()
    {
        await using var f = await Fixture.Create();
        var prepared = await f.Prepare();
        f.Price = 1400000;
        var changed = await f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        changed.Status.Should().Be("PriceChanged"); f.Created.Should().Be(0);
        changed.Draft!.ConfirmToken.Should().NotBe(prepared.ConfirmToken);
        await FluentActions.Awaiting(() => f.Service.ConfirmAsync(changed.Draft.ConfirmToken!, 1, new(false), default)).Should().ThrowAsync<ValidationException>();
        await f.Service.ConfirmAsync(changed.Draft.ConfirmToken!, 1, new(true), default);
        f.Created.Should().Be(1);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("other-user")]
    [InlineData("edited")]
    [InlineData("discarded")]
    public async Task Confirmation_refuses_expired_wrong_owner_or_changed_drafts(string reason)
    {
        await using var f = await Fixture.Create();
        var prepared = await f.Prepare();
        if (reason == "expired") { f.Db.AssistantConfirmations.Single().ExpiresAt = DateTime.UtcNow.AddMinutes(-1); await f.Db.SaveChangesAsync(); }
        if (reason == "edited") await f.Service.PatchAsync(f.ConversationId, 1, prepared.Version, JsonSerializer.SerializeToElement(new { customerNote = "Updated" }), default);
        if (reason == "discarded") await f.Service.DiscardAsync(f.ConversationId, 1, default);
        await FluentActions.Awaiting(() => f.Service.ConfirmAsync(prepared.ConfirmToken!, reason == "other-user" ? 2 : 1, new(), default)).Should().ThrowAsync<Exception>();
        f.Created.Should().Be(0);
    }

    [Fact]
    public async Task Optimistic_draft_version_preserves_concurrent_chat_edits()
    {
        await using var f = await Fixture.Create();
        var prepared = await f.Prepare();
        await f.Service.PatchAsync(f.ConversationId, 1, prepared.Version, JsonSerializer.SerializeToElement(new { customerNote = "Chat edit" }), default);
        await FluentActions.Awaiting(() => f.Service.PatchAsync(f.ConversationId, 1, prepared.Version, JsonSerializer.SerializeToElement(new { customerNote = "Old wizard" }), default)).Should().ThrowAsync<AppException>();
        (await f.Service.GetAsync(f.ConversationId, 1, default))!.Slots.CustomerNote.Should().Be("Chat edit");
    }

    [Theory]
    [InlineData("Da Nang", true)]
    [InlineData("TP. Đà Nẵng", true)]
    [InlineData("Thành phố Đà Nẵng", true)]
    [InlineData("Ha Noi", false)]
    public async Task Booking_draft_matches_the_catalog_province_used_by_chat_search(string province, bool matches)
    {
        await using var f = await Fixture.Create();
        f.Db.Area.Add(new Area { Id = 1, Province = "Thành phố Đà Nẵng", District = "Test area" });
        (await f.Db.Vehicles.SingleAsync()).AreaId = 1;
        await f.Db.SaveChangesAsync();
        var conversation = (await f.Documents.ReadAsync<AssistantConversation>(x => x.Id == f.ConversationId, default)).Single();
        conversation.StateJson = JsonSerializer.Serialize(new { activeFilters = new { province } }, AgentJson.Options);
        await f.Documents.ApplyAsync(0, [MongoAssistantDocuments.Change(conversation)], default);
        if (matches)
            (await f.Prepare()).Status.Should().Be("AwaitingConfirm");
        else
            await FluentActions.Awaiting(() => f.Prepare()).Should().ThrowAsync<ValidationException>();
        f.Created.Should().Be(0);
    }

    [Fact]
    public async Task Delivery_without_verified_tariff_cannot_prepare_or_create_a_booking()
    {
        await using var f = await Fixture.Create();
        var start = DateTimeOffset.UtcNow.AddDays(2);
        var draft = await f.Service.PatchAsync(f.ConversationId, 1, 0, JsonSerializer.SerializeToElement(new
        { vehicleId = 12, startAt = start, endAt = start.AddDays(2), pickupMode = "delivery", pickupAddress = "Test delivery address" }), default);
        await FluentActions.Awaiting(() => f.Service.PrepareAsync(f.ConversationId, 1, draft.Version, default))
            .Should().ThrowAsync<ValidationException>();
        f.Created.Should().Be(0);
        f.Db.AssistantConfirmations.Should().BeEmpty();
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public AppDbContext Db { get; } = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        public IAssistantDocuments Documents { get; } = new MemoryAssistantDocuments();
        public Guid ConversationId { get; } = Guid.NewGuid();
        public decimal Price { get; set; } = 1000000;
        public int Created { get; private set; }
        public BookingDraftService Service { get; private set; } = null!;
        public static async Task<Fixture> Create()
        {
            var f = new Fixture();
            f.Db.Users.Add(new User { Id = 1, Email = "test@invalid", FullName = "Test", Status = "Active" });
            f.Db.Roles.Add(new Role { Id = 1, Name = "Customer" }); f.Db.UserRoles.Add(new UserRole { UserId = 1, RoleId = 1 });
            await f.Documents.ApplyAsync(0, [MongoAssistantDocuments.Change(new AssistantConversation { Id = f.ConversationId, UserId = 1 })], default);
            f.Db.Vehicles.Add(new Vehicle { Id = 12, Status = "Approved", Address = "Test pickup", DepositPercent = 20 });
            await f.Db.SaveChangesAsync();
            var pricing = Proxy<IDynamicPricingService>((m, a) => Task.FromResult(new PricingQuoteResponse { QuoteId = Guid.NewGuid().ToString(), VehicleId = 12,
                StartDateTime = (DateTime)a![1]!, EndDateTime = (DateTime)a[2]!, TotalDynamicPrice = f.Price, RentalDays = 2, ExpiresAt = DateTime.UtcNow.AddMinutes(10) }));
            async Task<BookingResponse> CreateBooking(object?[]? a) {
                var request = (CreateBookingRequest)a![0]!;
                request.ExpectedTotal.Should().Be(f.Price);
                request.ExpectedDeposit.Should().Be(f.Price * 0.2m);
                f.Created++;
                f.Db.Bookings.Add(new Booking { Id = 71, CustomerId = 1, VehicleId = 12 }); await f.Db.SaveChangesAsync();
                return new BookingResponse { Id = 71, BookingCode = "B71" };
            }
            var bookings = Proxy<IBookingService>((m, a) => m.Name == "CreateAsync" ? CreateBooking(a) : throw new InvalidOperationException());
            f.Service = new(f.Db, new AssistantDocumentSession(f.Db, f.Documents, NullLogger<AssistantDocumentSession>.Instance), pricing, Proxy<IPromotionService>(), Proxy<IBookingRepository>((m, a) => Task.FromResult(false)), bookings,
                Proxy<IPaymentService>(), new ConfigurationBuilder().Build());
            return f;
        }
        public async Task<DraftResponse> Prepare()
        {
            var start = DateTimeOffset.UtcNow.AddDays(2);
            var draft = await Service.PatchAsync(ConversationId, 1, 0, JsonSerializer.SerializeToElement(new { vehicleId = 12, startAt = start, endAt = start.AddDays(2), pickupMode = "self_pickup" }), default);
            return await Service.PrepareAsync(ConversationId, 1, draft.Version, default);
        }
        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?>? invoke = null) where T : class
    {
        var proxy = DispatchProxy.Create<T, AssistantToolProxy>();
        ((AssistantToolProxy)(object)proxy).Handler = invoke ?? ((method, _) => throw new InvalidOperationException("Unexpected call: " + method.Name));
        return proxy;
    }
}
