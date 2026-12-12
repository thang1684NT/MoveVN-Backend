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
    [InlineData("{\"type\":\"Boat\"}")]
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
    public async Task Quick_booking_keeps_the_selected_vehicle_and_requires_both_dates_before_quoting()
    {
        await using var f = await Fixture.Create();
        var selected = await f.Service.PatchAsync(f.ConversationId, 1, 0, JsonSerializer.SerializeToElement(new { vehicleId = 12 }), default);
        selected.Slots.VehicleId.Should().Be(12);
        selected.Missing.Should().Contain(["startAt", "endAt", "pickupMode"]);
        selected.Quote.Should().BeNull();
        selected.ConfirmToken.Should().BeNull();
        await FluentActions.Awaiting(() => f.Service.PrepareAsync(f.ConversationId, 1, selected.Version, default)).Should().ThrowAsync<ValidationException>();
        f.Created.Should().Be(0);

        var start = DateTimeOffset.UtcNow.AddDays(2);
        var withDates = await f.Service.PatchAsync(f.ConversationId, 1, selected.Version,
            JsonSerializer.SerializeToElement(new { startAt = start, endAt = start.AddDays(2), pickupMode = "self_pickup" }), default);
        var prepared = await f.Service.PrepareAsync(f.ConversationId, 1, withDates.Version, default);
        prepared.Slots.VehicleId.Should().Be(12);
        prepared.Quote!.VehicleId.Should().Be(12);
        prepared.ConfirmToken.Should().NotBeNullOrEmpty();
        f.Created.Should().Be(0);
        await f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        f.CreatedRequest!.VehicleId.Should().Be(12);
        f.CreatedRequest.StartDate.Should().Be(start.UtcDateTime);
        f.CreatedRequest.EndDate.Should().Be(start.AddDays(2).UtcDateTime);
        f.Created.Should().Be(1);
    }

    [Fact]
    public async Task Changing_quick_booking_dates_requotes_and_invalidates_the_old_confirmation()
    {
        await using var f = await Fixture.Create();
        var prepared = await f.Prepare();
        var newReturn = prepared.Slots.EndAt!.Value.AddDays(1);
        var edited = await f.Service.PatchAsync(f.ConversationId, 1, prepared.Version,
            JsonSerializer.SerializeToElement(new { endAt = newReturn }), default);
        edited.Quote!.EndAt.Should().Be(newReturn);
        edited.ConfirmToken.Should().NotBeNullOrEmpty().And.NotBe(prepared.ConfirmToken);
        await FluentActions.Awaiting(() => f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default)).Should().ThrowAsync<AppException>();
        f.Created.Should().Be(0);
        var confirmed = await f.Service.ConfirmAsync(edited.ConfirmToken!, 1, new(), default);
        confirmed.Status.Should().Be("PaymentPending");
        f.CreatedRequest!.StartDate.Should().Be(prepared.Slots.StartAt!.Value.UtcDateTime);
        f.CreatedRequest.EndDate.Should().Be(newReturn.UtcDateTime);
        f.Created.Should().Be(1);
    }

    [Fact]
    public async Task Payment_link_failure_keeps_the_committed_quick_booking_and_confirmation_replay()
    {
        await using var f = await Fixture.Create();
        var prepared = await f.Prepare();
        var first = await f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        first.Status.Should().Be("PaymentPending");
        first.BookingId.Should().Be(71);
        first.Payment.Should().BeNull();
        first.Message.Should().Contain("Đơn đã tạo");
        f.PaymentLinkCalls.Should().Be(1);
        var replay = await f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        replay.BookingId.Should().Be(first.BookingId);
        replay.Status.Should().Be("PaymentPending");
        f.Created.Should().Be(1);
        f.PaymentLinkCalls.Should().Be(1);
        await FluentActions.Awaiting(() => f.Service.PaymentLinkAsync(f.ConversationId, 1, default)).Should().ThrowAsync<HttpRequestException>();
        f.PaymentLinkCalls.Should().Be(2);
        f.Created.Should().Be(1);
        (await f.Service.GetAsync(f.ConversationId, 1, default))!.BookingId.Should().Be(first.BookingId);
    }

    [Theory]
    [InlineData("past-pickup")]
    [InlineData("return-before-pickup")]
    [InlineData("equal-dates")]
    public async Task Invalid_quick_booking_dates_are_rejected_without_overwriting_the_prepared_draft(string scenario)
    {
        await using var f = await Fixture.Create();
        var prepared = await f.Prepare();
        var start = scenario == "past-pickup" ? DateTimeOffset.UtcNow.AddDays(-1) : prepared.Slots.StartAt!.Value;
        var end = scenario == "return-before-pickup" ? start.AddHours(-1) : scenario == "equal-dates" ? start : prepared.Slots.EndAt!.Value;
        await FluentActions.Awaiting(() => f.Service.PatchAsync(f.ConversationId, 1, prepared.Version,
            JsonSerializer.SerializeToElement(new { startAt = start, endAt = end }), default)).Should().ThrowAsync<ValidationException>();
        var saved = (await f.Service.GetAsync(f.ConversationId, 1, default))!;
        saved.Version.Should().Be(prepared.Version);
        saved.Slots.StartAt.Should().Be(prepared.Slots.StartAt);
        saved.Slots.EndAt.Should().Be(prepared.Slots.EndAt);
        saved.Quote!.QuoteId.Should().Be(prepared.Quote!.QuoteId);
        f.Created.Should().Be(0);
    }

    [Theory]
    [InlineData("get")]
    [InlineData("patch")]
    [InlineData("prepare")]
    [InlineData("confirm")]
    [InlineData("payment-link")]
    public async Task Another_active_customer_cannot_read_edit_or_confirm_the_quick_booking(string action)
    {
        await using var f = await Fixture.Create();
        f.Db.Users.Add(new User { Id = 2, Email = "other-customer@test.invalid", FullName = "Other customer", Status = "Active" });
        f.Db.UserRoles.Add(new UserRole { UserId = 2, RoleId = 1 });
        await f.Db.SaveChangesAsync();
        var prepared = await f.Prepare();
        async Task Attempt()
        {
            switch (action)
            {
                case "get": await f.Service.GetAsync(f.ConversationId, 2, default); break;
                case "patch": await f.Service.PatchAsync(f.ConversationId, 2, prepared.Version, JsonSerializer.SerializeToElement(new { customerNote = "Other customer edit" }), default); break;
                case "prepare": await f.Service.PrepareAsync(f.ConversationId, 2, prepared.Version, default); break;
                case "confirm": await f.Service.ConfirmAsync(prepared.ConfirmToken!, 2, new(), default); break;
                case "payment-link": await f.Service.PaymentLinkAsync(f.ConversationId, 2, default); break;
            }
        }
        var denied = await FluentActions.Awaiting(Attempt).Should().ThrowAsync<AppException>();
        denied.Which.ErrorCode.Should().Be(MoveVN.Application.Common.Errors.ErrorCode.NOT_FOUND);
        (await f.Service.GetAsync(f.ConversationId, 1, default))!.Version.Should().Be(prepared.Version);
        f.Created.Should().Be(0);
        f.PaymentLinkCalls.Should().Be(0);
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

    [Fact]
    public async Task Customer_form_dates_are_shared_with_reopened_conversation_state_and_sparse_clears()
    {
        await using var f = await Fixture.Create();
        var start = DateTimeOffset.UtcNow.AddDays(2);
        var draft = await f.Service.PatchAsync(f.ConversationId, 1, 0, JsonSerializer.SerializeToElement(new { startAt = start, endAt = start.AddDays(2) }), default);
        var initial = (await f.Documents.ReadAsync<AssistantConversation>(item => item.Id == f.ConversationId, default)).Single();
        var editedStart = start.AddDays(5);
        draft = await f.Service.PatchAsync(f.ConversationId, 1, draft.Version, JsonSerializer.SerializeToElement(new { startAt = editedStart, endAt = editedStart.AddDays(3) }), default);
        var reopenedSession = new AssistantDocumentSession(f.Db, f.Documents, NullLogger<AssistantDocumentSession>.Instance);
        var store = new ConversationContextStore(f.Db, reopenedSession);
        var state = await store.LoadAsync(f.ConversationId, 1, default);
        DateTimeOffset.Parse(state.ActiveFilters["startAt"]!.GetValue<string>()).Should().Be(draft.Slots.StartAt);
        DateTimeOffset.Parse(state.ActiveFilters["endAt"]!.GetValue<string>()).Should().Be(draft.Slots.EndAt);
        state.SlotEvidence["startAt"].Origin.Should().Be("CustomerForm");
        state.SlotEvidence["startAt"].Confirmation.Should().Be("Confirmed");
        state.SlotEvidence["startAt"].Precision.Should().Be("DateTime");
        state.BookingProgress!.PickupTime.Should().Be(editedStart.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm"));
        state.BookingProgress.ReturnTime.Should().Be(editedStart.AddDays(3).ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm"));
        var after = (await f.Documents.ReadAsync<AssistantConversation>(item => item.Id == f.ConversationId, default)).Single();
        after.StateVersion.Should().BeGreaterThan(initial.StateVersion);
        draft = await f.Service.PatchAsync(f.ConversationId, 1, draft.Version, JsonSerializer.SerializeToElement(new { endAt = (DateTimeOffset?)null }), default);
        state = await store.LoadAsync(f.ConversationId, 1, default);
        DateTimeOffset.Parse(state.ActiveFilters["startAt"]!.GetValue<string>()).Should().Be(editedStart);
        state.ActiveFilters["endAt"].Should().BeNull();
        state.SlotEvidence.Should().NotContainKey("endAt");
        state.BookingProgress!.ReturnDate.Should().BeNull();
        state.BookingProgress.ReturnTime.Should().BeNull();
        var beforeUnrelated = (await f.Documents.ReadAsync<AssistantConversation>(item => item.Id == f.ConversationId, default)).Single().StateVersion;
        await f.Service.PatchAsync(f.ConversationId, 1, draft.Version, JsonSerializer.SerializeToElement(new { customerNote = "Keep dates" }), default);
        (await f.Documents.ReadAsync<AssistantConversation>(item => item.Id == f.ConversationId, default)).Single().StateVersion.Should().Be(beforeUnrelated);
    }

    [Fact]
    public async Task An_agent_patch_cannot_create_customer_form_date_authority()
    {
        await using var f = await Fixture.Create();
        var now = DateTime.UtcNow;
        var messageId = Guid.NewGuid(); var attempt = Guid.NewGuid();
        f.Db.AssistantOperationReceipts.Add(new AssistantOperationReceipt { OperationId = messageId, ActorId = 1, ConversationId = f.ConversationId,
            Kind = "turn", Status = "Processing", AttemptId = attempt, TurnSequence = 1, LeaseUntil = now.AddMinutes(1), DeadlineAt = now.AddMinutes(1) });
        await f.Db.SaveChangesAsync();
        using var turn = new AssistantTurnExecution(messageId, f.ConversationId, 1, attempt, 1, now, now.AddMinutes(1), 0, null, 0);
        await f.Service.PatchAsync(f.ConversationId, 1, 0, JsonSerializer.SerializeToElement(new { startAt = DateTimeOffset.UtcNow.AddDays(2) }), default);
        var conversation = (await f.Documents.ReadAsync<AssistantConversation>(item => item.Id == f.ConversationId, default)).Single();
        conversation.StateVersion.Should().Be(0);
        var state = JsonSerializer.Deserialize<ConversationState>(conversation.StateJson, AgentJson.Options)!;
        state.ActiveFilters["startAt"].Should().BeNull();
        state.SlotEvidence.Should().NotContainKey("startAt");
    }

    [Theory]
    [InlineData("7 seats please")]
    [InlineData("not automatic")]
    public async Task Observed_customer_filters_invalidate_a_prepared_draft_before_planner_failure(string text)
    {
        await using var f = await Fixture.Create();
        var prepared = await f.Prepare();
        var session = new AssistantDocumentSession(f.Db, f.Documents, NullLogger<AssistantDocumentSession>.Instance);
        var store = new ConversationContextStore(f.Db, session);
        var state = await store.LoadAsync(f.ConversationId, 1, default);
        state.ActiveFilters["transmission"] = "Automatic";
        await store.SaveAsync(f.ConversationId, 1, state, default);
        var service = new AssistantService(f.Db, session, new TestAssistantScheduler(), new MoveVN.Infrastructure.Persistence.Repositories.SupportTickets.SupportTicketRepository(f.Db));
        var message = await service.SendAsync(f.ConversationId, 1, new(Guid.NewGuid(), text), default);
        var provider = new FakeAssistantProvider { Failure = new AssistantProviderException("AI_TIMEOUT") };
        await new AssistantProcessor(f.Db, session, provider, provider, provider, new FakeAssistantNotifications(), NullLogger<AssistantProcessor>.Instance,
            contextStore: store, draftService: f.Service).ProcessMessageAsync(message.Id, default);
        var after = await f.Service.GetAsync(f.ConversationId, 1, default);
        after!.Version.Should().BeGreaterThan(prepared.Version);
        after.Status.Should().Be("Collecting");
        after.Quote.Should().BeNull();
        f.Created.Should().Be(0);
    }

    [Fact]
    public async Task Honda_city_booking_repeats_the_schedule_and_accepts_a_repeated_delivery_reply_through_final_validation()
    {
        await using var f = await Fixture.Create();
        var vehicle = await f.Db.Vehicles.SingleAsync();
        vehicle.Brand = new VehicleBrand { Id = 1, Name = "Honda" };
        vehicle.Model = new VehicleModel { Id = 1, BrandId = 1, Name = "City" };
        vehicle.Area = new Area { Id = 1, Province = "Thành phố Đà Nẵng", District = "Phường Hòa Cường" };
        f.Db.Add(vehicle.Brand);
        f.Db.Add(vehicle.Model);
        f.Db.Add(vehicle.Area);
        await f.Db.SaveChangesAsync();
        var session = new AssistantDocumentSession(f.Db, f.Documents, NullLogger<AssistantDocumentSession>.Instance);
        var store = new ConversationContextStore(f.Db, session);
        await store.SaveAsync(f.ConversationId, 1, new ConversationState {
            FocusVehicleId = 12, SelectedVehicle = new(12, "Honda City"),
            ShownVehicles = [new(1, 12, 525000, "Honda City")]
        }, default);
        var service = new AssistantService(f.Db, session, new TestAssistantScheduler(), new MoveVN.Infrastructure.Persistence.Repositories.SupportTickets.SupportTicketRepository(f.Db));
        var ai = new HondaBookingClient();
        var processor = new AssistantProcessor(f.Db, session, ai, ai, ai, new FakeAssistantNotifications(),
            NullLogger<AssistantProcessor>.Instance, contextStore: store, draftService: f.Service);
        var first = await Reply("hondacity đi , tôi muốn đặt 8 giờ ngày mai, trả 8 giờ ngày 12/12");
        first.Content.Should().Contain("Honda City").And.Contain(ai.PickupDay.ToString("dd/MM/yyyy") + " 08:00")
            .And.Contain(ai.ReturnDay.ToString("dd/MM/yyyy") + " 08:00").And.Contain("Bạn tự đến nhận xe hay muốn giao xe?");
        first.ReasonCode.Should().Be("BOOKING_PICKUP_MODE_REQUIRED");
        foreach (var _ in Enumerable.Range(0, 2))
        {
            var answer = await Reply("Giao ở 72 Núi Thành, Hòa Cường, Đà Nẵng.");
            answer.ReasonCode.Should().Be("BOOKING_LOCATION_REQUIRED", answer.Content);
            answer.Content.Should().Contain("72 Núi Thành, Hòa Cường, Đà Nẵng")
                .And.Contain(ai.PickupDay.ToString("dd/MM/yyyy") + " 08:00")
                .And.Contain(ai.ReturnDay.ToString("dd/MM/yyyy") + " 08:00")
                .And.NotContain("nguồn chính sách");
            answer.Blocks.Should().ContainSingle(block => block.Type == "addressCard");
            answer.Actions.Should().NotContain(action => action.Type == "RequestHandoff");
            answer.RentalPeriod!.StartAt.Should().EndWith("T08:00:00+07:00");
        }
        ai.Plans.Should().Be(3); // One semantic interpretation per reply; no prose generation or policy verification call.
        var draft = await f.Service.GetAsync(f.ConversationId, 1, default);
        draft!.Quote.Should().BeNull();
        f.Created.Should().Be(0);

        async Task<AssistantAnswer> Reply(string text)
        {
            var sent = await service.SendAsync(f.ConversationId, 1, new(Guid.NewGuid(), text), default);
            await processor.ProcessMessageAsync(sent.Id, default);
            var result = await service.GetMessageAsync(f.ConversationId, sent.Id, 1, default);
            result.Status.Should().Be("Completed", result.ErrorCode);
            return result.Answer!;
        }
    }

    private sealed class HondaBookingClient : IAssistantAiClient, IAssistantTools, IAssistantRetrievalClient
    {
        public DateOnly PickupDay { get; } = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7).AddDays(1));
        public DateOnly ReturnDay => PickupDay.AddDays(1);
        public int Plans { get; private set; }
        public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct)
        {
            Plans++;
            var text = history[^1].Content;
            var values = text.StartsWith("Giao", StringComparison.Ordinal)
                ? new Dictionary<string, string> { ["pickupMode"] = "delivery", ["pickupAddress"] = "72 Núi Thành, Hòa Cường, Đà Nẵng" }
                : new Dictionary<string, string> { ["pickupDate"] = PickupDay.ToString("yyyy-MM-dd"), ["returnDate"] = ReturnDay.ToString("yyyy-MM-dd"),
                    ["pickupTime"] = "08:00", ["returnTime"] = "08:00" };
            return Task.FromResult(new AssistantPlan(text, [new("vehicles.detail", JsonSerializer.SerializeToElement(new { id = 12 }))]) {
                Intent = "BOOKING_REQUEST", RentalUpdate = JsonSerializer.SerializeToElement(values.ToDictionary(item => item.Key,
                    item => new { value = item.Value, evidence = text })) });
        }
        public Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct) => throw new InvalidOperationException("Booking replies should not need another model call");
        public Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query, CancellationToken ct) => throw new InvalidOperationException("Supplying a delivery address does not need policy retrieval");
        public Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct) => Task.FromResult(new AssistantToolResult("vehicles.detail",
            JsonSerializer.SerializeToElement(new { id = 12, brandName = "Honda", modelName = "City", pricePerDay = 525000 })));
    }

    [Fact]
    public async Task A_booking_step_does_not_mark_an_inherited_policy_answer_as_verified()
    {
        await using var f = await Fixture.Create();
        var answer = new AssistantAnswer("Unverified delivery terms", [new(1, 1, "Delivery", "delivery", "Delivery terms")], [], []);
        var result = await new AssistantBookingFlowService(f.Service).ContinueAsync(answer, ChatDeliveryState(), f.ConversationId, 1, default);
        result.Content.Should().Contain(answer.Content).And.Contain("72 Núi Thành");
        result.PolicyVerified.Should().BeFalse();
        result.Sources.Should().Equal(answer.Sources);
    }

    [Theory]
    [InlineData("vi", "Nhận xe: 01/01/2070 08:00", "Địa chỉ yêu cầu giao xe: 72 Núi Thành", "Bạn tự đến nhận xe hay muốn giao xe?")]
    [InlineData("en", "Pickup: 2070-01-01 08:00", "Requested delivery address: 72 Núi Thành", "Will you collect the vehicle or request delivery?")]
    public async Task Application_booking_instructions_keep_the_customer_schedule_and_address_in_both_languages(string locale, string pickup, string address, string instruction)
    {
        await using var f = await Fixture.Create();
        using var turn = new AssistantTurnExecution(Guid.NewGuid(), f.ConversationId, 1, Guid.NewGuid(), 1,
            DateTime.UtcNow, DateTime.UtcNow.AddMinutes(1), 0, null, 0) { ReplyLocale = locale };
        // Render the pickup-mode question without a draft write/active turn receipt.
        var state = ChatDeliveryState();
        state.BookingProgress!.PickupMode = null;
        var result = await new AssistantBookingFlowService(f.Service).ContinueAsync(new("Booking", [], [], []), state, f.ConversationId, 1, default);
        result.Content.Should().Contain(pickup).And.Contain(instruction);
        result.PolicyVerified.Should().BeTrue();
        result.QuickReplies.Should().HaveCount(2);
        // The address branch is covered through the real draft service and final
        // processor in the Honda transcript test; rendering itself needs no AI call.
        var summary = AssistantBookingContinuation.Summary(ChatDeliveryState().BookingProgress!, "Honda City", locale);
        summary.Should().Contain(pickup).And.Contain(address);
    }

    [Fact]
    public async Task Chat_delivery_keeps_the_transcript_then_quotes_only_after_the_customer_selects_coordinates()
    {
        await using var f = await Fixture.Create();
        var state = ChatDeliveryState();
        var flow = new AssistantBookingFlowService(f.Service);
        var result = await flow.ContinueAsync(new("Booking", [], [], []), state, f.ConversationId, 1, default);
        result.ReasonCode.Should().Be("BOOKING_LOCATION_REQUIRED");
        var card = result.Blocks.Single(); card.Type.Should().Be("addressCard");
        card.Data.GetProperty("query").GetString().Should().Be("72 Núi Thành, Đà Nẵng");
        var pending = await f.Service.GetAsync(f.ConversationId, 1, default);
        pending!.Missing.Should().Contain("pickupCoordinates");
        pending.Quote.Should().BeNull(); f.Created.Should().Be(0);
        await f.Service.PatchAsync(f.ConversationId, 1, pending.Version, JsonSerializer.SerializeToElement(new {
            pickupAddress = "72 Núi Thành, Đà Nẵng", pickupLatitude = 16.1m, pickupLongitude = 108m }), default);
        var store = new ConversationContextStore(f.Db, new AssistantDocumentSession(f.Db, f.Documents, NullLogger<AssistantDocumentSession>.Instance));
        state = await store.LoadAsync(f.ConversationId, 1, default);
        state.BookingProgress!.PickupLatitude.Should().Be(16.1m);
        result = await flow.ContinueAsync(new("Continue", [], [], []), state, f.ConversationId, 1, default);
        result.ReasonCode.Should().Be("BOOKING_READY");
        var quote = result.Blocks.Single().Data.GetProperty("quote");
        quote.GetProperty("deliveryFee").GetDecimal().Should().Be(61000m);
        quote.GetProperty("total").GetDecimal().Should().Be(1061000m);
        result.Blocks.Single().Type.Should().Be("confirmCard");
        f.Created.Should().Be(0); // Preparing and selecting a location never creates a booking.
    }

    [Fact]
    public async Task Editing_a_delivery_address_clears_coordinates_and_the_old_confirmation_becomes_stale()
    {
        await using var f = await Fixture.Create();
        var prepared = await f.PrepareDelivery();
        var store = new ConversationContextStore(f.Db, new AssistantDocumentSession(f.Db, f.Documents, NullLogger<AssistantDocumentSession>.Instance));
        var state = await store.LoadAsync(f.ConversationId, 1, default);
        const string message = "giao ở 74 Núi Thành, Đà Nẵng";
        AssistantRentalUnderstanding.Apply(state, JsonSerializer.SerializeToElement(new { pickupAddress = new { value = "74 Núi Thành, Đà Nẵng", evidence = message } }),
            message, Guid.NewGuid(), 1, DateTime.UtcNow);
        state.BookingProgress!.PickupLatitude.Should().BeNull();
        await f.Service.InvalidateForStateChangeAsync(f.ConversationId, 1, default);
        var result = await new AssistantBookingFlowService(f.Service).ContinueAsync(new("Edit", [], [], []), state, f.ConversationId, 1, default);
        result.Blocks.Single().Type.Should().Be("addressCard");
        await FluentActions.Awaiting(() => f.Service.ConfirmAsync(prepared.ConfirmToken!, 1, new(), default)).Should().ThrowAsync<AppException>();
        f.Created.Should().Be(0);
    }

    [Fact]
    public async Task Address_card_version_cannot_overwrite_a_newer_trip_and_owner_account_cannot_prepare_a_customer_draft()
    {
        await using var f = await Fixture.Create();
        var first = await f.Service.PatchAsync(f.ConversationId, 1, 0, JsonSerializer.SerializeToElement(new { vehicleId = 12, pickupMode = "delivery" }), default);
        await f.Service.PatchAsync(f.ConversationId, 1, first.Version, JsonSerializer.SerializeToElement(new { customerNote = "newer change" }), default);
        await FluentActions.Awaiting(() => f.Service.PatchAsync(f.ConversationId, 1, first.Version, JsonSerializer.SerializeToElement(new {
            pickupAddress = "Old address", pickupLatitude = 16.1m, pickupLongitude = 108m }), default)).Should().ThrowAsync<AppException>();
        await FluentActions.Awaiting(() => f.Service.PatchAsync(f.ConversationId, 3, null, JsonSerializer.SerializeToElement(new { vehicleId = 12 }), default)).Should().ThrowAsync<AppException>();
        f.Created.Should().Be(0);
    }

    [Fact]
    public async Task Chat_reports_the_real_delivery_validation_problem_without_claiming_a_quote_or_creation()
    {
        await using var f = await Fixture.Create();
        var state = ChatDeliveryState();
        state.BookingProgress!.PickupLatitude = 17m; state.BookingProgress.PickupLongitude = 108m;
        var answer = await new AssistantBookingFlowService(f.Service).ContinueAsync(new("Booking", [], [], []), state, f.ConversationId, 1, default);
        answer.ReasonCode.Should().Be("BOOKING_VALIDATION_REQUIRED");
        answer.Blocks.Should().BeEmpty(); f.Created.Should().Be(0);
    }

    private static ConversationState ChatDeliveryState()
    {
        var state = new ConversationState { FocusVehicleId = 12, SelectedVehicle = new(12, "Fortuner") };
        const string message = "nhận 1/1/2070 8h trả 3/1/2070 8h, giao ở 72 Núi Thành, Đà Nẵng";
        var values = new Dictionary<string, string> { ["pickupDate"] = "2070-01-01", ["returnDate"] = "2070-01-03", ["pickupTime"] = "08:00",
            ["returnTime"] = "08:00", ["pickupMode"] = "delivery", ["pickupAddress"] = "72 Núi Thành, Đà Nẵng" };
        AssistantRentalUnderstanding.Apply(state, JsonSerializer.SerializeToElement(values.ToDictionary(item => item.Key, item => new { value = item.Value, evidence = message })),
            message, Guid.NewGuid(), 1, DateTime.UtcNow);
        return state;
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public AppDbContext Db { get; } = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        public IAssistantDocuments Documents { get; } = new MemoryAssistantDocuments();
        public Guid ConversationId { get; } = Guid.NewGuid();
        public decimal Price { get; set; } = 1000000;
        public int Created { get; private set; }
        public int PaymentLinkCalls { get; private set; }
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
            f.Db.Users.Add(new User { Id = 3, Status = "Active", Email = "owner@test.invalid" });
            f.Db.Vehicles.Add(new Vehicle { Id = 12, OwnerId = 3, Status = "Approved", Address = "Test pickup", DepositPercent = 20, Latitude = 16m, Longitude = 108m });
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
                Proxy<IPaymentService>((m, a) => { f.PaymentLinkCalls++; throw new HttpRequestException("Synthetic payment provider unavailable"); }), new ConfigurationBuilder().Build(), systemConfigs:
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
