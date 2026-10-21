using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Promotions.Interfaces;

public interface ISponsorObligationRepository
{
    Task<SponsorObligation?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<SponsorObligation?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken ct = default);
    Task<List<SponsorObligation>> GetByBookingAsync(long bookingId, CancellationToken ct = default);
    Task<decimal> GetCommittedTotalSinceAsync(DateTime sinceUtc, CancellationToken ct = default);
    Task<decimal> GetPaidTotalSinceAsync(DateTime sinceUtc, CancellationToken ct = default);
    Task AddAsync(SponsorObligation obligation, CancellationToken ct = default);
    void Update(SponsorObligation obligation);
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
