using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

internal sealed class BookingFinancialReportReader(AppDbContext db)
{
    // Keep consistent with VerifiedBookingCollections. Fully refunded payments retain their gross/refund history.
    internal IQueryable<Payment> Payments(IQueryable<Booking> bookings) => db.Payments.AsNoTracking()
        .Where(p => bookings.Any(b => b.Id == p.BookingId)
            && (p.Type == "BookingDeposit" || p.Type == "BookingDepositTopUp" || p.Type == "BookingBalance")
            && (p.Status == PaymentStatus.Paid || p.Status == PaymentStatus.PartiallyRefunded || p.Status == PaymentStatus.Refunded));

    internal IQueryable<WalletTransaction> Ledger(IQueryable<Booking> bookings) =>
        from t in db.WalletTransactions.AsNoTracking()
        join w in db.Wallets.AsNoTracking() on t.WalletId equals w.Id
        join b in bookings on t.ReferenceId equals b.Id
        where t.Status == "Completed" && (
            (t.Type == WalletTransactionType.PlatformFeeRevenue &&
                (t.IdempotencyKey.StartsWith("booking_platform_fee_") || t.IdempotencyKey.StartsWith("booking_cancel_platform_fee_")
                    || t.IdempotencyKey.StartsWith("fee_receivable_revenue_")))
            || (w.UserId == b.OwnerId && (t.Type == WalletTransactionType.BookingEarning
                || t.Type == WalletTransactionType.BookingEarningReversal || t.Type == WalletTransactionType.SponsorSubsidy)))
        select t;

    internal IQueryable<BookingSurcharge> Surcharges(IQueryable<Booking> bookings) => db.BookingSurcharges.AsNoTracking()
        .Where(s => bookings.Any(b => b.Id == s.BookingId));

    private static IQueryable<BookingFinancialAmounts> Contracts(IQueryable<Booking> bookings) => bookings.Select(b => new BookingFinancialAmounts
    {
        BookingValue = b.TotalAmount, DepositRequired = b.DepositAmount,
        DirectPaymentPlanned = b.TotalAmount > b.DepositAmount ? b.TotalAmount - b.DepositAmount : 0m,
        SecurityDeposit = b.SecurityDepositAmount, PlatformFeePlanned = b.PlatformFee,
        DeliveryFee = b.DeliveryFee, PromotionDiscount = b.PromotionDiscount,
        EscrowHeld = b.EscrowStatus == "Held" && b.EscrowSettledAt == null ? b.EscrowAmount : 0m
    });

    public async Task<BookingFinancialAmounts> TotalsAsync(IQueryable<Booking> bookings, CancellationToken ct)
    {
        // Planned totals exclude cancelled/rejected contracts. Actual payments and refunds include them.
        var totals = await ContractTotals(bookings).SingleOrDefaultAsync(ct) ?? new();
        totals.EscrowHeld = await bookings.Where(b => b.EscrowStatus == "Held" && b.EscrowSettledAt == null)
            .SumAsync(b => (decimal?)b.EscrowAmount, ct) ?? 0m;
        var payments = await PaymentTotals(Payments(bookings).GroupBy(_ => 1L)).SingleOrDefaultAsync(ct);
        var ledger = await LedgerTotals(Ledger(bookings).GroupBy(_ => 1L)).SingleOrDefaultAsync(ct);
        var surcharges = await SurchargeTotals(Surcharges(bookings).GroupBy(_ => 1L)).SingleOrDefaultAsync(ct);
        Apply(totals, payments, ledger, surcharges);
        return totals;
    }

    public async Task<Dictionary<long, BookingFinancialAmounts>> RowsAsync(IQueryable<Booking> bookings, CancellationToken ct)
    {
        var contracts = await bookings.Select(b => new { b.Id, Amounts = ContractsForRow(b) }).ToListAsync(ct);
        var payments = await PaymentTotals(Payments(bookings).GroupBy(p => p.BookingId!.Value)).ToDictionaryAsync(x => x.Id, ct);
        var ledger = await LedgerTotals(Ledger(bookings).GroupBy(t => t.ReferenceId!.Value)).ToDictionaryAsync(x => x.Id, ct);
        var surcharges = await SurchargeTotals(Surcharges(bookings).GroupBy(s => s.BookingId)).ToDictionaryAsync(x => x.Id, ct);
        foreach (var row in contracts) Apply(row.Amounts, payments.GetValueOrDefault(row.Id), ledger.GetValueOrDefault(row.Id), surcharges.GetValueOrDefault(row.Id));
        return contracts.ToDictionary(x => x.Id, x => x.Amounts);
    }

    // Only used in the final projection, after SQL selects the bounded page's bookings.
    private static BookingFinancialAmounts ContractsForRow(Booking b) => new()
    {
        BookingValue = b.TotalAmount, DepositRequired = b.DepositAmount,
        DirectPaymentPlanned = Math.Max(b.TotalAmount - b.DepositAmount, 0m),
        SecurityDeposit = b.SecurityDepositAmount, PlatformFeePlanned = b.PlatformFee,
        DeliveryFee = b.DeliveryFee, PromotionDiscount = b.PromotionDiscount,
        EscrowHeld = b.EscrowStatus == "Held" && b.EscrowSettledAt == null ? b.EscrowAmount : 0m
    };

    internal static IQueryable<BookingFinancialAmounts> ContractTotals(IQueryable<Booking> bookings) =>
        Contracts(bookings.Where(b => b.Status != "Cancelled" && b.Status != "Rejected")).GroupBy(_ => 1).Select(g => new BookingFinancialAmounts
        {
            BookingValue = g.Sum(x => x.BookingValue), DepositRequired = g.Sum(x => x.DepositRequired),
            DirectPaymentPlanned = g.Sum(x => x.DirectPaymentPlanned), SecurityDeposit = g.Sum(x => x.SecurityDeposit),
            PlatformFeePlanned = g.Sum(x => x.PlatformFeePlanned), DeliveryFee = g.Sum(x => x.DeliveryFee),
            PromotionDiscount = g.Sum(x => x.PromotionDiscount)
        });

    internal sealed class Totals
    {
        public long Id { get; init; }
        public decimal First { get; init; }
        public decimal Second { get; init; }
        public decimal Third { get; init; }
    }

    internal static IQueryable<Totals> PaymentTotals(IQueryable<IGrouping<long, Payment>> groups) => groups.Select(g => new Totals
    {
        Id = g.Key,
        First = g.Sum(p => p.Amount > 0m ? p.Amount : 0m),
        Second = g.Sum(p => p.Status == PaymentStatus.Refunded ? (p.Amount > 0m ? p.Amount : 0m)
            : p.RefundedAmount <= 0m ? 0m : p.RefundedAmount > p.Amount ? (p.Amount > 0m ? p.Amount : 0m) : p.RefundedAmount)
    });
    internal static IQueryable<Totals> LedgerTotals(IQueryable<IGrouping<long, WalletTransaction>> groups) => groups.Select(g => new Totals
    {
        Id = g.Key,
        First = g.Sum(t => t.Type == WalletTransactionType.PlatformFeeRevenue ? t.Amount : 0m),
        Second = g.Sum(t => t.Type == WalletTransactionType.BookingEarning || t.Type == WalletTransactionType.BookingEarningReversal ? t.Amount : 0m),
        Third = g.Sum(t => t.Type == WalletTransactionType.SponsorSubsidy ? t.Amount : 0m)
    });
    internal static IQueryable<Totals> SurchargeTotals(IQueryable<IGrouping<long, BookingSurcharge>> groups) => groups.Select(g => new Totals
    {
        Id = g.Key,
        First = g.Sum(s => s.Status == "Paid" || s.Status == "Charged" || s.Status == "PaidExternal" || s.Status == "Unpaid" || s.Status == "ExternalPending" ? s.Amount : 0m),
        Second = g.Sum(s => s.Status == "Paid" || s.Status == "Charged" || s.Status == "PaidExternal" ? s.Amount : 0m),
        Third = g.Sum(s => s.Status == "Unpaid" || s.Status == "ExternalPending" ? s.Amount : 0m)
    });
    private static void Apply(BookingFinancialAmounts amounts, Totals? payments, Totals? ledger, Totals? surcharges)
    {
        amounts.OnlineCollected = payments?.First ?? 0m; amounts.OnlineRefunded = payments?.Second ?? 0m;
        amounts.PlatformFeeRecorded = ledger?.First ?? 0m; amounts.OwnerWalletNet = ledger?.Second ?? 0m;
        amounts.SponsorSubsidy = ledger?.Third ?? 0m;
        amounts.Surcharges = surcharges?.First ?? 0m; amounts.SurchargesPaid = surcharges?.Second ?? 0m;
        amounts.SurchargesOutstanding = surcharges?.Third ?? 0m;
    }
}
