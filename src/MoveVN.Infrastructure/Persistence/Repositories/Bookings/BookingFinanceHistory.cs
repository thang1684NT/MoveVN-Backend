using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Repositories.Bookings;

// Reads financial history from existing SQL audit rows and confirmed surcharge records.
public static class BookingFinanceHistory
{
    public const string DirectReceiptAction = "Booking.DirectRentalReceipt";
    public const string SurchargeReceiptAction = "Booking.SurchargeReceipt";

    public static IQueryable<AuditLog> DirectReceipts(AppDbContext db) => db.AuditLogs.AsNoTracking()
        .Where(x => x.EntityType == "Booking" && x.EntityId != null && x.Action == DirectReceiptAction);

    public static IQueryable<AuditLog> SurchargeReceipts(AppDbContext db) => db.AuditLogs.AsNoTracking()
        .Where(x => x.EntityType == "Booking" && x.EntityId != null && x.Action == SurchargeReceiptAction);

    public static BookingDirectReceipt ReadDirect(AuditLog log)
    {
        var receipt = JsonSerializer.Deserialize<BookingDirectReceipt>(log.NewValue ?? "null")
            ?? throw new InvalidOperationException("Missing direct rental receipt details.");
        receipt.Id = log.Id; receipt.BookingId = log.EntityId!.Value;
        receipt.ConfirmedBy = log.ActorId ?? receipt.ConfirmedBy; receipt.CreatedAt = log.CreatedAt;
        return receipt;
    }

    public static BookingSurchargeReceipt ReadSurcharge(AuditLog log)
    {
        var receipt = JsonSerializer.Deserialize<BookingSurchargeReceipt>(log.NewValue ?? "null")
            ?? throw new InvalidOperationException("Missing surcharge receipt details.");
        receipt.Id = log.Id; receipt.BookingId = log.EntityId!.Value; receipt.CreatedAt = log.CreatedAt;
        return receipt;
    }

    public static async Task<List<BookingSurchargeReceipt>> ReadSurchargesAsync(AppDbContext db, IQueryable<Booking> bookings, CancellationToken ct)
    {
        var history = await (from log in SurchargeReceipts(db)
            join booking in bookings on log.EntityId equals (long?)booking.Id select log).ToListAsync(ct);
        var receipts = history.Select(ReadSurcharge).ToList();
        // Already confirmed legacy fees are read as a baseline without a backfill or schema change.
        var legacy = await (from fee in db.BookingSurcharges.AsNoTracking()
            join booking in bookings on fee.BookingId equals booking.Id
            where fee.Status == "PaidExternal" select fee).ToListAsync(ct);
        var sources = receipts.Select(x => x.SourceKey).ToHashSet(StringComparer.Ordinal);
        foreach (var fee in legacy)
        {
            if (sources.Contains($"external_surcharge_{fee.Id}")) continue;
            if (fee.CalculationMethod == "Adjustment" && receipts.Any(x => x.BookingId == fee.BookingId
                && x.Type == "ExternalSurcharge" && x.SurchargeTermId == fee.BookingSurchargeTermId && x.FeeType == fee.FeeType
                && x.SourceKey.StartsWith("surcharge_refund_", StringComparison.Ordinal))) continue;
            receipts.Add(new() { BookingId = fee.BookingId, Amount = fee.Amount, SourceKey = $"external_surcharge_{fee.Id}",
                SurchargeTermId = fee.BookingSurchargeTermId, FeeType = fee.FeeType, CreatedAt = fee.UpdatedAt });
        }
        return receipts;
    }
}
