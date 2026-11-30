using MoveVN.Application.Modules.Bookings.DTOs;

namespace MoveVN.Application.Modules.Bookings.Services;

public partial class BookingService
{
    public Task<OwnerFinancialAlerts> GetOwnerFinancialAlertsAsync(long ownerId, CancellationToken ct = default)
        => _repo.GetOwnerFinancialAlertsAsync(ownerId, ct);
}
