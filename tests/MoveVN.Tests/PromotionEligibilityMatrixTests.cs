using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

/// <summary>
/// The shared eligibility rule is the single source of truth for preview, listing
/// and checkout. These cases pin the approved business matrix, especially the rule
/// that OwnerId scope applies to Owner, Shared AND System promotions.
/// </summary>
public class PromotionEligibilityMatrixTests
{
    private static readonly DateTime Now = new(2026, 10, 31, 0, 0, 0, DateTimeKind.Utc);

    private static Promotion Promo(string whoBears, long? ownerId) => new()
    {
        Id = 1,
        Code = "TEST",
        Name = "Test",
        DiscountType = "Fixed",
        DiscountValue = 100_000m,
        VehicleType = "All",
        WhoBears = whoBears,
        OwnerId = ownerId,
        OwnerBearsPercent = whoBears == "Shared" ? 50m : null,
        StartAt = Now.AddDays(-1),
        EndAt = Now.AddDays(1),
        MaxUsageCount = 100,
        UsageCount = 0,
        IsActive = true,
        ApprovalStatus = "Approved",
        CreatedByRole = "Admin",
    };

    private static Vehicle VehicleOwnedBy(long ownerId) => new()
    {
        Id = 10 + ownerId,
        OwnerId = ownerId,
        VehicleType = "Motorbike",
        Status = "Approved",
    };

    // ---- OwnerId = A: scope holds regardless of WhoBears ----

    [Theory]
    [InlineData("Owner")]
    [InlineData("Shared")]
    [InlineData("System")]
    public void OwnerScopedPromotion_AllowsOnlyThatOwnersVehicle(string whoBears)
    {
        var promo = Promo(whoBears, ownerId: 4);

        Assert.Null(PromotionEligibility.Check(
            promo, Now, VehicleOwnedBy(4), orderAmount: 500_000m, enforceParticipation: true));

        var failure = PromotionEligibility.Check(
            promo, Now, VehicleOwnedBy(5), orderAmount: 500_000m, enforceParticipation: true);
        Assert.NotNull(failure);
        Assert.Contains("chủ xe được chỉ định", failure);
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("Shared")]
    [InlineData("System")]
    public void OwnerScopedPromotion_DoesNotNeedOptIn(string whoBears)
    {
        // Participation is N/A for OwnerId = A: the assignment itself is the scope.
        Assert.Null(PromotionEligibility.Check(
            Promo(whoBears, ownerId: 4),
            Now,
            VehicleOwnedBy(4),
            orderAmount: 500_000m,
            participationStatus: OwnerPromotionParticipationStatuses.Rejected,
            enforceParticipation: true));
    }

    // ---- OwnerId = null + Owner: per-owner opt-in campaign ----

    [Theory]
    [InlineData(OwnerPromotionParticipationStatuses.Pending)]
    [InlineData(OwnerPromotionParticipationStatuses.Rejected)]
    [InlineData(OwnerPromotionParticipationStatuses.Withdrawn)]
    [InlineData(null)]
    public void GlobalOwnerCampaign_RejectsWithoutAcceptedParticipation(string? status)
    {
        var failure = PromotionEligibility.Check(
            Promo("Owner", ownerId: null),
            Now,
            VehicleOwnedBy(5),
            orderAmount: 500_000m,
            participationStatus: status,
            enforceParticipation: true);

        Assert.NotNull(failure);
        Assert.Contains("Chủ xe", failure);
    }

    [Fact]
    public void GlobalOwnerCampaign_AllowsParticipatingOwner()
    {
        Assert.Null(PromotionEligibility.Check(
            Promo("Owner", ownerId: null),
            Now,
            VehicleOwnedBy(4),
            orderAmount: 500_000m,
            participationStatus: OwnerPromotionParticipationStatuses.Accepted,
            enforceParticipation: true));
    }

    [Fact]
    public void GlobalOwnerCampaign_ParticipationIsPerOwner()
    {
        var promo = Promo("Owner", ownerId: null);

        Assert.Null(PromotionEligibility.Check(
            promo, Now, VehicleOwnedBy(4), 500_000m,
            OwnerPromotionParticipationStatuses.Accepted, enforceParticipation: true));

        Assert.NotNull(PromotionEligibility.Check(
            promo, Now, VehicleOwnedBy(5), 500_000m,
            OwnerPromotionParticipationStatuses.Pending, enforceParticipation: true));
    }

    // ---- OwnerId = null + Shared: same opt-in rule (global shared campaign) ----

    [Theory]
    [InlineData(OwnerPromotionParticipationStatuses.Pending)]
    [InlineData(OwnerPromotionParticipationStatuses.Rejected)]
    [InlineData(OwnerPromotionParticipationStatuses.Withdrawn)]
    public void GlobalSharedCampaign_RejectsWithoutAcceptedParticipation(string status)
    {
        Assert.NotNull(PromotionEligibility.Check(
            Promo("Shared", ownerId: null),
            Now,
            VehicleOwnedBy(5),
            orderAmount: 500_000m,
            participationStatus: status,
            enforceParticipation: true));
    }

    [Fact]
    public void GlobalSharedCampaign_AllowsParticipatingOwner()
    {
        Assert.Null(PromotionEligibility.Check(
            Promo("Shared", ownerId: null),
            Now,
            VehicleOwnedBy(5),
            orderAmount: 500_000m,
            participationStatus: OwnerPromotionParticipationStatuses.Accepted,
            enforceParticipation: true));
    }

    // ---- System global: platform-funded, no owner opt-in ----

    [Fact]
    public void SystemGlobal_AllowsAnyVehicle_WithoutParticipation()
    {
        Assert.Null(PromotionEligibility.Check(
            Promo("System", ownerId: null),
            Now,
            VehicleOwnedBy(5),
            orderAmount: 500_000m,
            participationStatus: null,
            enforceParticipation: true));

        // With no vehicle at all it is still a public offer.
        Assert.Null(PromotionEligibility.Check(
            Promo("System", ownerId: null),
            Now,
            vehicle: null,
            orderAmount: 500_000m,
            enforceParticipation: true));
    }

    [Fact]
    public void SystemScopedToOwner_StillRejectsAnotherOwnersVehicle()
    {
        var failure = PromotionEligibility.Check(
            Promo("System", ownerId: 4),
            Now,
            VehicleOwnedBy(5),
            orderAmount: 500_000m,
            enforceParticipation: true);

        Assert.NotNull(failure);
        Assert.Contains("chủ xe được chỉ định", failure);
    }

    // ---- vehicle type / window / order amount ----

    [Fact]
    public void VehicleTypeMismatch_IsRejected()
    {
        var promo = Promo("System", ownerId: null);
        promo.VehicleType = "Car";

        var failure = PromotionEligibility.Check(
            promo, Now, VehicleOwnedBy(4), orderAmount: 500_000m, enforceParticipation: true);

        Assert.NotNull(failure);
        Assert.Contains("ô tô", failure);
    }

    [Fact]
    public void ExpiredPromotion_IsRejected()
    {
        var promo = Promo("System", ownerId: null);
        promo.EndAt = Now.AddMinutes(-1);

        Assert.NotNull(PromotionEligibility.CheckBasics(promo, Now));
    }

    [Fact]
    public void BelowMinimumOrder_IsRejected()
    {
        var promo = Promo("System", ownerId: null);
        promo.MinOrderAmount = 300_000m;

        var failure = PromotionEligibility.CheckBasics(promo, Now, orderAmount: 250_000m);
        Assert.NotNull(failure);
        Assert.Contains("tối thiểu", failure);
    }
}
