using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public class SponsorObligationRepository : ISponsorObligationRepository
{
    private readonly AppDbContext _ctx;

    public SponsorObligationRepository(AppDbContext ctx)
    {
        _ctx = ctx;
    }

    public async Task<SponsorObligation?> GetByIdAsync(long id, CancellationToken ct = default)
        => await _ctx.SponsorObligations.FindAsync(new object[] { id }, ct);

    public async Task<SponsorObligation?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken ct = default)
        => await _ctx.SponsorObligations.FirstOrDefaultAsync(o => o.IdempotencyKey == idempotencyKey, ct);

    public async Task<List<SponsorObligation>> GetByBookingAsync(long bookingId, CancellationToken ct = default)
        => await _ctx.SponsorObligations
            .Where(o => o.BookingId == bookingId)
            .OrderBy(o => o.Id)
            .ToListAsync(ct);

    public async Task<decimal> GetCommittedTotalSinceAsync(DateTime sinceUtc, CancellationToken ct = default)
    {
        var query = _ctx.SponsorObligations.Where(o => o.CreatedAt >= sinceUtc);
        return await query.AnyAsync(ct) ? await query.SumAsync(o => o.ObligatedAmount, ct) : 0m;
    }

    public async Task<decimal> GetPaidTotalSinceAsync(DateTime sinceUtc, CancellationToken ct = default)
    {
        var query = _ctx.SponsorObligations.Where(o => o.CreatedAt >= sinceUtc && o.PaidAmount > 0m);
        return await query.AnyAsync(ct) ? await query.SumAsync(o => o.PaidAmount, ct) : 0m;
    }

    public async Task AddAsync(SponsorObligation obligation, CancellationToken ct = default)
        => await _ctx.SponsorObligations.AddAsync(obligation, ct);

    public void Update(SponsorObligation obligation)
        => _ctx.SponsorObligations.Update(obligation);

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
        => await _ctx.SaveChangesAsync(ct);
}
