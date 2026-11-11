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
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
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
    public async Task Delivery_quotes_use_the_existing_booking_tariff_and_include_the_fee_in_total_and_deposit()
    {
        await using var f = await Fixture.Create();
        var vehicle = await f.Db.Vehicles.SingleAsync();
        vehicle.Latitude = 16m; vehicle.Longitude = 108m;
        vehicle.DeliveryFreeRadiusKm = 5m; vehicle.DeliveryFeePerKm = 10000m; vehicle.DeliveryMaxRadiusKm = 50m;
        await f.Db.SaveChangesAsync();
        var start = DateTimeOffset.UtcNow.AddDays(2);
        var draft = await f.Service.PatchAsync(f.ConversationId, 1, 0, JsonSerializer.SerializeToElement(new {
            vehicleId = 12, startAt = start, endAt = start.AddDays(2), pickupMode = "delivery",
            pickupAddress = "Điểm nhận đã chọn", pickupLatitude = 16.1m, pickupLongitude = 108m
        }), default);
        var prepared = await f.Service.PrepareAsync(f.ConversationId, 1, draft.Version, default);
        prepared.Quote!.DeliveryFee.Should().Be(61000m);
        prepared.Quote.Total.Should().Be(1061000m);
        prepared.Quote.Deposit.Should().Be(212200m);
        prepared.ConfirmToken.Should().NotBeNullOrEmpty();
        f.Created.Should().Be(0);
    }

    [Fact]
    public async Task Delivery_without_selected_coordinates_cannot_prepare_or_create_a_booking()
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

    [Fact]
    public async Task Delivery_confirmation_keeps_selected_coordinates_fee_and_idempotency()
    {
        await using var f = await Fixture.Create();
        var prepared = await f.PrepareDelivery();
        await f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        await f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        f.Created.Should().Be(1);
        f.CreatedRequest!.PickupAddress.Should().Be("Điểm giao đã chọn");
        f.CreatedRequest.PickupLatitude.Should().Be(16.1m);
        f.CreatedRequest.PickupLongitude.Should().Be(108m);
        f.CreatedRequest.PickupAtVehicle.Should().BeFalse();
        f.CreatedRequest.ExpectedTotal.Should().Be(1061000m);
    }

    [Fact]
    public async Task Chat_requote_uses_the_customer_selected_delivery_point_without_model_coordinates()
    {
        await using var f = await Fixture.Create();
        var prepared = await f.PrepareDelivery();
        var registry = new ToolRegistry(f.Db, null!, null!, null!, f.Service, null!, null!);
        var result = await registry.ExecuteAsync(new("requote", "pricing.quote", JsonSerializer.SerializeToElement(new {
            vehicleId = 12, startAt = prepared.Slots.StartAt, endAt = prepared.Slots.EndAt
        })), f.ConversationId, 1, "Customer", new(), default);
        result.Ok.Should().BeTrue();
        result.Data.GetProperty("deliveryFee").GetDecimal().Should().Be(61000m);
        result.Data.GetProperty("total").GetDecimal().Should().Be(1061000m);
        f.Created.Should().Be(0);
        var changed = await registry.ExecuteAsync(new("different-place", "pricing.quote", JsonSerializer.SerializeToElement(new {
            vehicleId = 12, startAt = prepared.Slots.StartAt, endAt = prepared.Slots.EndAt, pickupAddress = "Địa chỉ khác do chat đề xuất"
        })), f.ConversationId, 1, "Customer", new(), default);
        changed.Ok.Should().BeFalse(); changed.Hint.Should().Contain("danh sách gợi ý");
        (await f.Service.GetAsync(f.ConversationId, 1, default))!.Slots.PickupAddress.Should().Be("Điểm giao đã chọn");
    }

    [Theory]
    [InlineData(false, 182000)]
    [InlineData(true, 61000)]
    public async Task Delivery_uses_admin_defaults_and_honors_vehicle_overrides(bool ownerPolicy, int fee)
    {
        await using var f = await Fixture.Create();
        f.DeliveryDefaults[SystemConfigKeys.DeliveryFreeRadiusKm] = 2m;
        f.DeliveryDefaults[SystemConfigKeys.DeliveryFeePerKm] = 20000m;
        if (ownerPolicy)
        {
            var vehicle = await f.Db.Vehicles.SingleAsync();
            vehicle.DeliveryFreeRadiusKm = 5; vehicle.DeliveryFeePerKm = 10000;
            await f.Db.SaveChangesAsync();
        }
        (await f.PrepareDelivery()).Quote!.DeliveryFee.Should().Be(fee);
    }

    [Fact]
    public async Task Free_delivery_keeps_a_verified_distance_and_does_not_discount_delivery_with_a_promo()
    {
        await using var f = await Fixture.Create();
        f.PromotionDiscount = 100000m;
        var prepared = await f.PrepareDelivery(latitude: 16.01m, promoCode: "TEST10");
        prepared.Quote!.DeliveryDistanceKm.Should().Be(1.1m);
        prepared.Quote.DeliveryFee.Should().Be(0);
        prepared.Quote.Total.Should().Be(900000m);
        prepared.Quote.Deposit.Should().Be(180000m);
        var edited = await f.Service.PatchAsync(f.ConversationId, 1, prepared.Version,
            JsonSerializer.SerializeToElement(new { pickupLatitude = 16.1m, pickupLongitude = 108m }), default);
        var paidDelivery = await f.Service.PrepareAsync(f.ConversationId, 1, edited.Version, default);
        paidDelivery.Quote!.PromotionDiscount.Should().Be(100000m);
        paidDelivery.Quote.DeliveryFee.Should().Be(61000m);
        paidDelivery.Quote.Total.Should().Be(961000m);
        // The server prices the rental itself (ApplyPromotionRequest.TotalAmount is
        // deprecated and ignored); the assistant must never send a client-supplied
        // amount as the promo base, so every recorded call carries zero.
        f.PromotionBases.Should().OnlyContain(amount => amount == 0m);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delivery_and_return_points_outside_booking_radius_cannot_be_prepared(bool returnPoint)
    {
        await using var f = await Fixture.Create();
        var start = DateTimeOffset.UtcNow.AddDays(2);
        var patch = new { vehicleId = 12, startAt = start, endAt = start.AddDays(2), pickupMode = "delivery",
            pickupAddress = "Điểm nhận", pickupLatitude = returnPoint ? 16.1m : 17m, pickupLongitude = 108m,
            returnAddress = returnPoint ? "Điểm trả" : null, returnLatitude = returnPoint ? 17m : (decimal?)null,
            returnLongitude = returnPoint ? 108m : (decimal?)null };
        var draft = await f.Service.PatchAsync(f.ConversationId, 1, 0, JsonSerializer.SerializeToElement(patch), default);
        var error = await FluentActions.Awaiting(() => f.Service.PrepareAsync(f.ConversationId, 1, draft.Version, default))
            .Should().ThrowAsync<ValidationException>();
        error.Which.Errors.Should().Contain(message => message.Contains("vượt quá phạm vi"));
        f.Created.Should().Be(0); f.Db.AssistantConfirmations.Should().BeEmpty();
    }

    [Fact]
    public async Task Editing_address_without_selecting_a_new_place_clears_old_coordinates_and_token()
    {
        await using var f = await Fixture.Create();
        var prepared = await f.PrepareDelivery();
        var edited = await f.Service.PatchAsync(f.ConversationId, 1, prepared.Version,
            JsonSerializer.SerializeToElement(new { pickupAddress = "Địa chỉ nhập tay khác" }), default);
        edited.Slots.PickupLatitude.Should().BeNull(); edited.Slots.PickupLongitude.Should().BeNull();
        edited.Missing.Should().Contain("pickupCoordinates"); edited.ConfirmToken.Should().BeNull();
        await FluentActions.Awaiting(() => f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default)).Should().ThrowAsync<Exception>();
        f.Created.Should().Be(0);
    }

    [Fact]
    public async Task A_delivery_tariff_change_requires_a_new_quote_and_confirmation()
    {
        await using var f = await Fixture.Create();
        var prepared = await f.PrepareDelivery();
        f.DeliveryDefaults[SystemConfigKeys.DeliveryFeePerKm] = 20000m;
        var changed = await f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        changed.Status.Should().Be("PriceChanged"); changed.Draft!.Quote!.DeliveryFee.Should().Be(122000m);
        f.Created.Should().Be(0);
        await FluentActions.Awaiting(() => f.Service.ConfirmAsync(changed.Draft.ConfirmToken!, 1, new(), default)).Should().ThrowAsync<ValidationException>();
        await f.Service.ConfirmAsync(changed.Draft.ConfirmToken!, 1, new(true), default);
        f.Created.Should().Be(1); f.CreatedRequest!.ExpectedTotal.Should().Be(1122000m);
    }

    [Fact]
    public async Task A_delivery_policy_change_is_checked_even_when_the_fee_remains_free()
    {
        await using var f = await Fixture.Create();
        var prepared = await f.PrepareDelivery(latitude: 16.01m);
        f.DeliveryDefaults[SystemConfigKeys.DeliveryMaxRadiusKm] = 60;
        var changed = await f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        changed.Status.Should().Be("PriceChanged"); changed.Draft!.Quote!.Total.Should().Be(prepared.Quote!.Total);
        f.Created.Should().Be(0);
    }

    [Fact]
    public void Public_booking_json_cannot_claim_the_trusted_self_pickup_flag() =>
        JsonSerializer.Deserialize<CreateBookingRequest>("{\"pickupAtVehicle\":true}", AgentJson.Options)!.PickupAtVehicle.Should().BeFalse();

    [Fact]
    public async Task Self_pickup_passes_the_owner_location_to_normal_booking()
    {
        await using var f = await Fixture.Create();
        var prepared = await f.Prepare();
        await f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        f.CreatedRequest!.PickupAtVehicle.Should().BeTrue();
        f.CreatedRequest.PickupAddress.Should().Be("Test pickup");
        f.CreatedRequest.PickupLatitude.Should().Be(16m);
        f.CreatedRequest.PickupLongitude.Should().Be(108m);
    }

    [Fact]
    public async Task Missing_vehicle_location_does_not_become_a_free_delivery_quote()
    {
        await using var f = await Fixture.Create();
        var vehicle = await f.Db.Vehicles.SingleAsync(); vehicle.Latitude = null; vehicle.Longitude = null;
        await f.Db.SaveChangesAsync();
        var error = await FluentActions.Awaiting(() => f.PrepareDelivery()).Should().ThrowAsync<ValidationException>();
        error.Which.Errors.Should().Contain(message => message.Contains("chưa có tọa độ"));
        f.Created.Should().Be(0);
    }

    [Fact]
    public async Task Stepwise_date_then_promotion_then_pickup_patches_preserve_required_slots()
    {
        await using var f = await Fixture.Create();
        var start = DateTimeOffset.UtcNow.AddDays(2);
        var draft = await f.Service.PatchAsync(f.ConversationId, 1, 0, JsonSerializer.SerializeToElement(new { vehicleId = 12, startAt = start, endAt = start.AddDays(2) }), default);
        draft.Missing.Should().Contain("pickupMode");
        draft = await f.Service.PatchAsync(f.ConversationId, 1, draft.Version, JsonSerializer.SerializeToElement(new { customerNote = "Gia đình" }), default);
        draft = await f.Service.PatchAsync(f.ConversationId, 1, draft.Version, JsonSerializer.SerializeToElement(new { pickupMode = "self_pickup" }), default);
        draft.Slots.StartAt.Should().Be(start);
        draft.Slots.EndAt.Should().Be(start.AddDays(2));
        draft.Missing.Should().BeEmpty();
        var quote = await f.Service.PrepareAsync(f.ConversationId, 1, draft.Version, default);
        quote.ConfirmToken.Should().NotBeNullOrEmpty();
        f.Created.Should().Be(0);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public AppDbContext Db { get; } = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        public IAssistantDocuments Documents { get; } = new MemoryAssistantDocuments();
        public Guid ConversationId { get; } = Guid.NewGuid();
        public decimal Price { get; set; } = 1000000;
        public int Created { get; private set; }
        public CreateBookingRequest? CreatedRequest { get; private set; }
        public Dictionary<string, decimal> DeliveryDefaults { get; } = new() {
            [SystemConfigKeys.DeliveryFreeRadiusKm] = 5m, [SystemConfigKeys.DeliveryFeePerKm] = 10000m, [SystemConfigKeys.DeliveryMaxRadiusKm] = 50m };
        public decimal PromotionDiscount { get; set; }
        public List<decimal> PromotionBases { get; } = [];
        public BookingDraftService Service { get; private set; } = null!;
        public static async Task<Fixture> Create()
        {
            var f = new Fixture();
            f.Db.Users.Add(new User { Id = 1, Email = "test@invalid", FullName = "Test", Status = "Active" });
            f.Db.Roles.Add(new Role { Id = 1, Name = "Customer" }); f.Db.UserRoles.Add(new UserRole { UserId = 1, RoleId = 1 });
            await f.Documents.ApplyAsync(0, [MongoAssistantDocuments.Change(new AssistantConversation { Id = f.ConversationId, UserId = 1 })], default);
            f.Db.Vehicles.Add(new Vehicle { Id = 12, Status = "Approved", Address = "Test pickup", DepositPercent = 20, Latitude = 16m, Longitude = 108m });
            await f.Db.SaveChangesAsync();
            var pricing = Proxy<IDynamicPricingService>((m, a) => Task.FromResult(new PricingQuoteResponse { QuoteId = Guid.NewGuid().ToString(), VehicleId = 12,
                StartDateTime = (DateTime)a![1]!, EndDateTime = (DateTime)a[2]!, TotalDynamicPrice = f.Price, RentalDays = 2, ExpiresAt = DateTime.UtcNow.AddMinutes(10) }));
            async Task<BookingResponse> CreateBooking(object?[]? a) {
                var request = (CreateBookingRequest)a![0]!;
                request.ExpectedTotal.Should().BeGreaterThan(0);
                request.ExpectedDeposit.Should().Be(Math.Round(request.ExpectedTotal!.Value * .2m, 0));
                f.CreatedRequest = request;
                f.Created++;
                f.Db.Bookings.Add(new Booking { Id = 71, CustomerId = 1, VehicleId = 12 }); await f.Db.SaveChangesAsync();
                return new BookingResponse { Id = 71, BookingCode = "B71" };
            }
            var bookings = Proxy<IBookingService>((m, a) => m.Name == "CreateAsync" ? CreateBooking(a) : throw new InvalidOperationException());
            f.Service = new(f.Db, new AssistantDocumentSession(f.Db, f.Documents, NullLogger<AssistantDocumentSession>.Instance), pricing,
                Proxy<IPromotionService>((m, a) => { f.PromotionBases.Add(((ApplyPromotionRequest)a![0]!).TotalAmount);
                    return Task.FromResult(new ApplyPromotionResponse { Success = true, DiscountAmount = f.PromotionDiscount }); }),
                Proxy<IBookingRepository>((m, a) => Task.FromResult(false)), bookings,
                Proxy<IPaymentService>(), new ConfigurationBuilder().Build(), systemConfigs:
                Proxy<ISystemConfigService>((m, a) => Task.FromResult(f.DeliveryDefaults[(string)a![0]!])));
            return f;
        }
        public async Task<DraftResponse> Prepare()
        {
            var start = DateTimeOffset.UtcNow.AddDays(2);
            var draft = await Service.PatchAsync(ConversationId, 1, 0, JsonSerializer.SerializeToElement(new { vehicleId = 12, startAt = start, endAt = start.AddDays(2), pickupMode = "self_pickup" }), default);
            return await Service.PrepareAsync(ConversationId, 1, draft.Version, default);
        }
        public async Task<DraftResponse> PrepareDelivery(decimal latitude = 16.1m, string? promoCode = null)
        {
            var start = DateTimeOffset.UtcNow.AddDays(2);
            var draft = await Service.PatchAsync(ConversationId, 1, 0, JsonSerializer.SerializeToElement(new { vehicleId = 12,
                startAt = start, endAt = start.AddDays(2), pickupMode = "delivery", pickupAddress = "Điểm giao đã chọn",
                pickupLatitude = latitude, pickupLongitude = 108m, promoCode }), default);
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
