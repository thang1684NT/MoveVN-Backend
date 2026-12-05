using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public sealed class AuditLogTargetResolver(AppDbContext context) : IAuditLogTargetResolver
{
    public async Task<IReadOnlyDictionary<(string EntityType, long EntityId), string>> ResolveAsync(
        IReadOnlyCollection<AuditLogDocument> logs, CancellationToken ct = default)
    {
        var targets = new Dictionary<(string, long), string>();
        var keys = logs.Where(l => l.EntityId is > 0)
            .Select(l => (l.EntityType, Id: l.EntityId!.Value)).Distinct().ToList();
        long[] Ids(string type) => keys.Where(k => k.EntityType == type).Select(k => k.Id).ToArray();

        foreach (var (type, id) in keys)
        {
            var url = type switch
            {
                "Booking" => $"/admin/bookings/{id}",
                "Vehicle" => $"/admin/vehicle-listings/{id}",
                "User" => $"/admin/users/{id}",
                "WithdrawalRequest" => $"/admin/withdrawals?withdrawalId={id}",
                "SystemConfig" => $"/admin/system-config#config-{id}",
                "Dispute" => $"/admin/disputes?disputeId={id}",
                _ => null,
            };
            if (url is not null) targets[(type, id)] = url;
        }

        // Các mã này thuộc bảng riêng; không được dùng như bookingId hoặc userId.
        var ids = Ids("Contract");
        if (ids.Length > 0)
            foreach (var row in await context.Contracts.AsNoTracking().Where(c => ids.Contains(c.Id))
                .Select(c => new { c.Id, c.BookingId }).ToListAsync(ct))
                targets[("Contract", row.Id)] = $"/admin/bookings/{row.BookingId}?contractId={row.Id}";

        ids = Ids("Wallet");
        if (ids.Length > 0)
            foreach (var row in await context.Wallets.AsNoTracking().Where(w => ids.Contains(w.Id))
                .Select(w => new { w.Id, w.UserId }).ToListAsync(ct))
                targets[("Wallet", row.Id)] = $"/admin/wallets?userId={row.UserId}";

        ids = Ids("OwnerProfile");
        if (ids.Length > 0)
            foreach (var row in await context.OwnerProfiles.AsNoTracking().Where(p => ids.Contains(p.Id))
                .Select(p => new { p.Id, p.UserId }).ToListAsync(ct))
                targets[("OwnerProfile", row.Id)] = $"/admin/users/{row.UserId}";

        ids = Ids("CustomerProfile");
        if (ids.Length > 0)
            foreach (var row in await context.CustomerProfiles.AsNoTracking().Where(p => ids.Contains(p.Id))
                .Select(p => new { p.Id, p.UserId }).ToListAsync(ct))
                targets[("CustomerProfile", row.Id)] = $"/admin/users/{row.UserId}";

        ids = Ids("Payment");
        if (ids.Length > 0)
            foreach (var row in await context.Payments.AsNoTracking().Where(p => ids.Contains(p.Id))
                .Select(p => new { p.Id, p.BookingId, p.PayerId }).ToListAsync(ct))
                targets[("Payment", row.Id)] = row.BookingId.HasValue
                    ? $"/admin/bookings/{row.BookingId.Value}" : $"/admin/wallets?userId={row.PayerId}";

        return targets;
    }
}
