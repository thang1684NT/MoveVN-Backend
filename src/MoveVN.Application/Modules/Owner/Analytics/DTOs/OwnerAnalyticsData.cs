using MoveVN.Application.Common.Models;

namespace MoveVN.Application.Modules.Owner.Analytics;

// Compact, detached read models shared by the analytics repository and application service.
public sealed record AnalyticsFleet(long Id, string Name, string Plate, string Type, string Status,
    string? Image, DateTime CreatedAt);
public sealed record AnalyticsTrip(long Id, long VehicleId, DateTime CreatedAt, DateTime Start,
    DateTime End, string Status, decimal Value, DateTime? CompletedAt);
public sealed record AnalyticsPosting(long VehicleId, DateTime CreatedAt, string Type, decimal Amount);
public sealed record AnalyticsRating(long VehicleId, DateTime CreatedAt, byte Value);
public sealed record AnalyticsDispute(long VehicleId, long BookingId, DateTime CreatedAt, string Status);

public sealed class OwnerAnalyticsData
{
    public List<OwnerVehicleOption> Options { get; init; } = [];
    public List<AnalyticsFleet> Fleet { get; init; } = [];
    public List<AnalyticsTrip> Trips { get; init; } = [];
    public List<AnalyticsPosting> Postings { get; init; } = [];
    public List<AnalyticsRating> Ratings { get; init; } = [];
    public List<AnalyticsDispute> Disputes { get; init; } = [];
    public int MissingCompletionDates { get; init; }
    public PagedResult<VehicleAnalyticsBooking> BookingHistory { get; init; } = new();
    public PagedResult<VehicleAnalyticsDispute> DisputeHistory { get; init; } = new();
}
