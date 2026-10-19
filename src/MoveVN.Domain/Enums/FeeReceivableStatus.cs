namespace MoveVN.Domain.Enums;

// Lifecycle of a platform-fee receivable owed by the OWNER to MoveVN.
// Created when the escrow amount that can pay the platform fee is smaller than
// the fee due (voucher larger than 50% of the pre-voucher rental). Terminal
// states: Paid, Waived, Cancelled. No state transition ever debits a wallet
// implicitly — every collection is an explicit, idempotent financial record.
public static class FeeReceivableStatus
{
    public const string Pending = "Pending";
    public const string PartiallyPaid = "PartiallyPaid";
    public const string Paid = "Paid";
    public const string Waived = "Waived";
    public const string Cancelled = "Cancelled";
}
