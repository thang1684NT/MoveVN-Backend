using MoveVN.Application.Common.Exceptions;

namespace MoveVN.Application.Modules.Payments.Services;

/// <summary>
/// Pure outstanding-balance math for the original booking (D6 design).
/// Operates ONLY on verified amounts: pending/failed payments must be excluded
/// by the caller — a payment link is never treated as collected money here.
/// Creating a link and collecting money remain separate operations.
/// </summary>
public static class RemainingBalanceCalculator
{
    public static decimal ComputeOutstanding(decimal totalAmount, decimal verifiedCollected, decimal verifiedRefunded)
    {
        if (totalAmount < 0m || verifiedCollected < 0m || verifiedRefunded < 0m)
            throw new ValidationException(["Số tiền không được âm."]);
        if (verifiedRefunded > verifiedCollected)
            throw new ValidationException(["Hoàn tiền không thể vượt số tiền đã thu — cần đối soát."]);

        return Math.Max(totalAmount - (verifiedCollected - verifiedRefunded), 0m);
    }

    public static void ValidatePaymentAmount(decimal amount, decimal outstanding)
    {
        if (amount <= 0m)
            throw new ValidationException(["Số tiền thanh toán phải lớn hơn 0."]);
        if (amount > outstanding)
            throw new ValidationException(["Số tiền vượt quá số còn phải thu — từ chối để chống thu trùng/vượt."]);
    }
}
