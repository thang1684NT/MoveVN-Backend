using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Services;

internal sealed record CapturedAudit(string Action, string EntityType, Func<long> Id, Dictionary<string, object?>? Before, Dictionary<string, object?> After);

internal static class AutomaticAuditCapture
{
    public static List<CapturedAudit> Capture(ChangeTracker tracker)
    {
        var result = new List<CapturedAudit>();
        foreach (var entry in tracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            var descriptor = entry.Entity switch {
                Vehicle v when entry.State == EntityState.Modified
                    && !Equals(entry.Property(nameof(Vehicle.Status)).OriginalValue, v.Status)
                    => ("Vehicle.StatusChanged", "Vehicle", (Func<long>)(() => v.Id), "Id OwnerId LicensePlate Status ApprovedBy ApprovedAt RejectionReason ModerationHoldReportId"),
                Wallet w => ("Wallet.BalanceChanged", "Wallet", (Func<long>)(() => w.Id), "Id UserId Balance TotalEarned TotalSpent Version"),
                WalletTransaction t => (entry.State == EntityState.Added ? "Wallet.TransactionRecorded" : "Wallet.TransactionUpdated", "Wallet", (Func<long>)(() => t.WalletId), "Id WalletId Type Amount BalanceAfter ReferenceId IdempotencyKey Note Status ExternalReference"),
                Payment p => (entry.State == EntityState.Added ? "Payment.Created" : "Payment.Updated", "Payment", (Func<long>)(() => p.Id), "Id BookingId PayerId Type Amount Currency Gateway GatewayTransactionId Status PaidAt RefundedAmount RefundedAt Note OrderCode ContractVersion Revision"),
                WithdrawalRequest w => (entry.State == EntityState.Added ? "Withdrawal.Created" : "Withdrawal.Updated", "WithdrawalRequest", (Func<long>)(() => w.Id), "Id UserId WalletTransactionId Amount BankName Status ProcessedBy ProcessNote ExternalTransactionRef ProcessedAt Version"),
                Booking b => ("Booking.Updated", "Booking", (Func<long>)(() => b.Id), "Id BookingCode CustomerId OwnerId VehicleId Status StartDate EndDate DepositAmount EscrowAmount EscrowStatus PlatformFee Revision"),
                InspectionReport r => ("Booking.InspectionChanged", "Booking", (Func<long>)(() => r.BookingId), "Id BookingId Type ActualReturnAt OdometerKm FuelLevel DamageNoted DamageDescription Version"),
                BookingSurcharge f => ("Booking.SurchargeChanged", "Booking", (Func<long>)(() => f.BookingId), "Id BookingId FeeType Amount Status Note"),
                Contract c => ("Contract.Updated", "Contract", (Func<long>)(() => c.Id), "Id BookingId ContractNumber Version Status OwnerId CustomerId OwnerSignStatus CustomerSignStatus"),
                _ => default,
            };
            if (descriptor.Item1 is null) continue;
            var fields = descriptor.Item4.Split(' ').ToHashSet();
            var properties = entry.Properties.Where(p => fields.Contains(p.Metadata.Name)).ToList();
            // Revisions/versions alone are not business changes.
            if (entry.State == EntityState.Modified && !properties.Any(p => p.Metadata.Name != "Revision"
                && !(p.Metadata.Name == "Version" && p.Metadata.ClrType == typeof(int)) && !Equals(p.OriginalValue, p.CurrentValue))) continue;
            if (entry.Entity is Wallet && entry.State == EntityState.Added && (decimal)entry.Property("Balance").CurrentValue! == 0) continue;
            var before = entry.State == EntityState.Added ? null : properties.ToDictionary(p => p.Metadata.Name, p => p.OriginalValue);
            var after = properties.ToDictionary(p => p.Metadata.Name, p => p.CurrentValue);
            // EF replaces temporary identity values on successful save.
            result.Add(new CapturedAudit(descriptor.Item1, descriptor.Item2, () => {
                foreach (var key in entry.Properties.Where(p => p.Metadata.IsPrimaryKey() || p.Metadata.IsForeignKey()))
                    if (after.ContainsKey(key.Metadata.Name)) after[key.Metadata.Name] = key.CurrentValue;
                return descriptor.Item3();
            }, before, after));
        }
        return result;
    }
}
