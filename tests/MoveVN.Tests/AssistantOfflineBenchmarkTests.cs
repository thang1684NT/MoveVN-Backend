using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Infrastructure.Services.Assistant;
using Xunit.Abstractions;

namespace MoveVN.Tests;

// Local processing only. Run this class alone with --logger "console;verbosity=detailed".
// Validate each result outside the timer. Timings are diagnostic, never a CI pass threshold.
public sealed class AssistantOfflineBenchmarkTests(ITestOutputHelper output)
{
    private const int Warmups = 5, Samples = 100;

    [Fact]
    public async Task Search_with_mocked_model_identity_and_catalog()
    {
        var conversation = Guid.NewGuid();
        var call = new AgentCall("search", "vehicles.search", JsonSerializer.SerializeToElement(new { keyword = "VF3" }));
        var vehicles = DispatchProxy.Create<IPublicVehicleService, AssistantSearchReuseTests.VehicleProxy>();
        var calls = 0;
        ((AssistantSearchReuseTests.VehicleProxy)(object)vehicles).Handler = args =>
        {
            calls++;
            var request = (PublicVehicleAiSearchRequest)args![0]!;
            if (request.CurrentFilters is not { ModelId: 3, BrandId: 1 } || request.SemanticQuery != null)
                throw new InvalidOperationException("Expected an exact model filter without vector ranking.");
            return Task.FromResult(new PublicVehicleAiSearchResponse {
                AppliedFilters = request.CurrentFilters,
                Result = new() { Items = [new() { Id = 8, BrandName = "VinFast", ModelName = "VF 3", SeatCount = 4,
                    PricePerDay = 500000, VehicleType = "Car", Year = 2025 }], TotalCount = 1, Page = 1, PageSize = 5 }
            });
        };
        var registry = new ToolRegistry(null!, null!, vehicles, null!, null!, null!, null!, new ModelStub());
        await MeasureAsync("vehicles.search", () => registry.ExecuteAsync(call, conversation, 42, "Customer", new(), default),
            result =>
            {
                Assert.Equal("ok", result.Status);
                Assert.Equal(8, Assert.Single(result.Data.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt64());
            });
        Assert.Equal(Warmups + Samples, calls);
    }

    [Fact]
    public async Task Confirmed_address_validation_and_card_with_mocked_quote()
    {
        var now = new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);
        var conversation = Guid.NewGuid();
        var start = new DateTimeOffset(now.AddDays(1));
        var end = start.AddDays(1);
        var slots = new DraftSlots { VehicleId = 12, StartAt = start, EndAt = end, PickupMode = "delivery",
            PickupAddress = "72 Núi Thành", PickupLatitude = 16.1m, PickupLongitude = 108m };
        var draft = new DraftResponse(Guid.NewGuid(), 8, "ReadyToQuote", slots, [], null, null, null, null, now.AddHours(1));
        var state = new ConversationState { FocusVehicleId = 12, SelectedVehicle = new(12, "Fortuner") };
        state.ActiveFilters["startAt"] = start.ToString("O");
        state.ActiveFilters["endAt"] = end.ToString("O");
        var proof = new SlotEvidence("CustomerForm", "Confirmed", null, null, null, now);
        state.SlotEvidence["startAt"] = state.SlotEvidence["endAt"] = proof with { Precision = "DateTime" };
        var trip = state.BookingProgress = AssistantRentalUnderstanding.Current(state);
        trip.PickupMode = slots.PickupMode;
        trip.PickupAddress = slots.PickupAddress;
        trip.PickupLatitude = slots.PickupLatitude;
        trip.PickupLongitude = slots.PickupLongitude;
        trip.Evidence["pickupAddress"] = trip.Evidence["pickupMode"] = proof;
        var prior = new AssistantAnswer("Chọn địa chỉ", [], [], []) {
            ReasonCode = "BOOKING_LOCATION_REQUIRED", SelectedVehicle = state.SelectedVehicle,
            RentalPeriod = AssistantBookingContinuation.ProgressPeriod(trip),
            Blocks = [new("addressCard", JsonSerializer.SerializeToElement(new { draft.DraftId, version = 7,
                slots.VehicleId, field = "pickup", query = "Núi Thành" }, AgentJson.Options))]
        };
        var quotes = DispatchProxy.Create<IAssistantDraftService, QuoteProxy>();
        var stub = (QuoteProxy)(object)quotes;
        stub.Prepared = draft with { Version = 9, Status = "AwaitingConfirm", ConfirmToken = "test",
            Quote = new("test", 12, start, end, 800000, 0, 0, 850000, 200000, 0, 50000, now.AddMinutes(10)) };
        var service = new AssistantBookingFlowService(quotes);
        await MeasureAsync("confirmed address", () =>
        {
            if (!AssistantAddressContinuation.CanContinue("Tiếp tục đặt xe với địa chỉ vừa xác nhận", state, draft, 8, prior, now))
                throw new InvalidOperationException("Expected a valid address continuation.");
            return service.ContinueAddressAsync(draft, state, conversation, 42, default);
        }, result =>
        {
            Assert.Equal("BOOKING_READY", result.ReasonCode);
            Assert.Equal("confirmCard", Assert.Single(result.Blocks).Type);
        });
        Assert.Equal(Warmups + Samples, stub.Calls);
    }

    private async Task MeasureAsync<T>(string scenario, Func<Task<T>> run, Action<T> validate)
    {
        for (var i = 0; i < Warmups; i++) validate(await run());
        var milliseconds = new double[Samples];
        for (var i = 0; i < Samples; i++)
        {
            var started = Stopwatch.GetTimestamp();
            var result = await run();
            milliseconds[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            validate(result);
        }
        Array.Sort(milliseconds);
        double Percentile(double p) => milliseconds[(int)Math.Ceiling(p * Samples) - 1];
        output.WriteLine(FormattableString.Invariant(
            $"Offline {scenario} | warmup={Warmups} n={Samples} P50={Percentile(0.50):F4} ms P95={Percentile(0.95):F4} ms"));
    }

    private sealed class ModelStub : IAssistantModelResolver
    {
        public Task<AssistantModelIdentity?> ResolveAsync(string? keyword, string vehicleType, CancellationToken ct)
            => Task.FromResult<AssistantModelIdentity?>(keyword == "VF3" && vehicleType == "Car" ? new(1, 3) : null);
    }

    public class QuoteProxy : DispatchProxy
    {
        public DraftResponse Prepared { get; set; } = null!;
        public int Calls { get; private set; }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(IAssistantDraftService.PrepareAsync) || args?[2] is not 8)
                throw new InvalidOperationException("Unexpected draft operation or version.");
            Calls++;
            return Task.FromResult(Prepared);
        }
    }
}
