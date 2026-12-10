using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;

namespace MoveVN.Infrastructure.Persistence.Repositories.Bookings;

public partial class BookingRepository
{
    public async Task<BookingOperationsSummary> GetOperationsSummaryAsync(DateTime asOfUtc, CancellationToken ct = default)
    {
        var rows = BookingOperationsQuery.Rows(_context, _context.Bookings.AsNoTracking());
        var pending = await BookingOperationsQuery.InQueue(rows, "Pending", asOfUtc).CountAsync(ct);
        var pickup = await BookingOperationsQuery.InQueue(rows, "PickupToday", asOfUtc).CountAsync(ct);
        var returned = await BookingOperationsQuery.InQueue(rows, "ReturnToday", asOfUtc).CountAsync(ct);
        var overdue = await BookingOperationsQuery.InQueue(rows, "Overdue", asOfUtc).CountAsync(ct);
        return new(asOfUtc, pending, pickup, returned, overdue);
    }
}
