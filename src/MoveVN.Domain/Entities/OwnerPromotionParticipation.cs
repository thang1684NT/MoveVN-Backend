namespace MoveVN.Domain.Entities;

/// <summary>
/// Per-owner opt-in for an Admin-published global campaign
/// (<c>Promotion.OwnerId == null</c> and <c>WhoBears</c> is Owner/Shared).
///
/// The absence of a row means the owner has not responded yet (Pending). A row is
/// only created when the owner accepts, rejects, or later withdraws. The unique
/// index on (PromotionId, OwnerId) is the concurrency guard: one owner can only
/// ever have one participation record per campaign.
/// </summary>
public class OwnerPromotionParticipation
{
    public long Id { get; set; }
    public long PromotionId { get; set; }
    public long OwnerId { get; set; }
    public string Status { get; set; } = OwnerPromotionParticipationStatuses.Pending;

    public DateTime? AcceptedAt { get; set; }
    public DateTime? RejectedAt { get; set; }
    public DateTime? WithdrawnAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Optimistic concurrency token for tracked updates (non-relational providers).</summary>
    public int Version { get; set; } = 1;
}

public static class OwnerPromotionParticipationStatuses
{
    public const string Pending = "Pending";
    public const string Accepted = "Accepted";
    public const string Rejected = "Rejected";
    public const string Withdrawn = "Withdrawn";
}
