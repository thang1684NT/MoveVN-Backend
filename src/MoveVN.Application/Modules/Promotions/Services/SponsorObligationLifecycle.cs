using MoveVN.Application.Common.Exceptions;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Promotions.Services;

/// <summary>
/// Pure lifecycle operations for <see cref="SponsorObligation"/> (D5 design).
/// Enforces: no duplicate obligation per key (caller checks persistence),
/// no payment above the eligible amount, no transition to Paid without a
/// confirmed payment recorded through <see cref="RecordPayment"/>, no edits
/// to terminal states, no negative amounts, no over-obligation totals.
/// This class performs NO database or wallet I/O; wiring it into booking/
/// settlement flows requires approved D5/D8/T1 policy and is NOT done here.
/// </summary>
public static class SponsorObligationLifecycle
{
    public static SponsorObligation CreateObligation(
        long bookingId,
        long promotionId,
        string sponsorType,
        decimal discountAmount,
        decimal systemShare,
        string idempotencyKey)
    {
        if (bookingId <= 0)
            throw new ValidationException(["BookingId phải lớn hơn 0."]);
        if (promotionId <= 0)
            throw new ValidationException(["PromotionId phải lớn hơn 0."]);
        if (sponsorType != SponsorType.Owner && sponsorType != SponsorType.System && sponsorType != SponsorType.Shared)
            throw new ValidationException(["SponsorType không hợp lệ."]);
        if (discountAmount < 0m)
            throw new ValidationException(["DiscountAmount không được âm."]);
        if (systemShare < 0m || systemShare > discountAmount)
            throw new ValidationException(["SystemShare phải nằm trong [0, DiscountAmount]."]);
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            throw new ValidationException(["IdempotencyKey bắt buộc."]);

        var now = DateTime.UtcNow;
        return new SponsorObligation
        {
            BookingId = bookingId,
            PromotionId = promotionId,
            SponsorType = sponsorType,
            DiscountAmount = discountAmount,
            OwnerShare = discountAmount - systemShare,
            ObligatedAmount = systemShare,
            EligibleAmount = 0m,
            PaidAmount = 0m,
            CancelledAmount = 0m,
            Status = SponsorObligationStatus.Pending,
            IdempotencyKey = idempotencyKey.Trim(),
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public static void GrantEligibility(SponsorObligation obligation, decimal eligibleAmount)
    {
        RequireStatus(obligation, [SponsorObligationStatus.Pending, SponsorObligationStatus.OnHold], nameof(GrantEligibility));
        if (eligibleAmount < 0m || eligibleAmount > obligation.ObligatedAmount - obligation.CancelledAmount)
            throw new ValidationException(["EligibleAmount phải nằm trong [0, Obligated - Cancelled]."]);

        obligation.EligibleAmount = eligibleAmount;
        obligation.Status = SponsorObligationStatus.Eligible;
        obligation.UpdatedAt = DateTime.UtcNow;
    }

    public static void RecordPayment(SponsorObligation obligation, decimal paidAmount)
    {
        RequireStatus(obligation, [SponsorObligationStatus.Eligible], nameof(RecordPayment));
        if (paidAmount <= 0m)
            throw new ValidationException(["PaidAmount phải lớn hơn 0."]);
        if (obligation.PaidAmount + paidAmount > obligation.EligibleAmount)
            throw new ValidationException(["Không được chi vượt số tiền đủ điều kiện."]);

        obligation.PaidAmount += paidAmount;
        if (obligation.PaidAmount == obligation.EligibleAmount)
            obligation.Status = SponsorObligationStatus.Paid;
        obligation.UpdatedAt = DateTime.UtcNow;
    }

    public static void Hold(SponsorObligation obligation, string reason)
    {
        RequireStatus(obligation, [SponsorObligationStatus.Pending, SponsorObligationStatus.Eligible], nameof(Hold));
        obligation.Status = SponsorObligationStatus.OnHold;
        obligation.Note = reason;
        obligation.UpdatedAt = DateTime.UtcNow;
    }

    public static void Resume(SponsorObligation obligation, string toStatus)
    {
        RequireStatus(obligation, [SponsorObligationStatus.OnHold], nameof(Resume));
        if (toStatus != SponsorObligationStatus.Pending && toStatus != SponsorObligationStatus.Eligible)
            throw new ValidationException(["Resume chỉ cho phép về Pending hoặc Eligible."]);

        obligation.Status = toStatus;
        obligation.UpdatedAt = DateTime.UtcNow;
    }

    public static void Cancel(SponsorObligation obligation, string reason)
    {
        RequireStatus(
            obligation,
            [SponsorObligationStatus.Pending, SponsorObligationStatus.OnHold, SponsorObligationStatus.Eligible],
            nameof(Cancel));

        obligation.CancelledAmount = obligation.ObligatedAmount - obligation.PaidAmount;
        obligation.Status = SponsorObligationStatus.Cancelled;
        obligation.Note = reason;
        obligation.UpdatedAt = DateTime.UtcNow;
    }

    public static void FlagForRecovery(SponsorObligation obligation, string reason)
    {
        RequireStatus(obligation, [SponsorObligationStatus.Paid], nameof(FlagForRecovery));
        obligation.Status = SponsorObligationStatus.RecoveryPending;
        obligation.Note = reason;
        obligation.UpdatedAt = DateTime.UtcNow;
    }

    private static void RequireStatus(SponsorObligation obligation, string[] allowed, string operation)
    {
        if (obligation is null)
            throw new ValidationException(["Obligation không tồn tại."]);
        if (!allowed.Contains(obligation.Status))
            throw new ValidationException([$"Không thể {operation} khi obligation ở trạng thái {obligation.Status}."]);
    }
}
