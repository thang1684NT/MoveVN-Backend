using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Repositories.Disputes;

public class TrafficFineRepository(AppDbContext db) : ITrafficFineRepository
{
    public Task<TrafficFineCase?> GetByDisputeIdAsync(long id, CancellationToken ct)
        => db.Set<TrafficFineCase>().Include(f => f.PaymentProofs).SingleOrDefaultAsync(f => f.DisputeId == id, ct);
    public Task<bool> NoticeExistsAsync(string key, CancellationToken ct)
        => db.Set<TrafficFineCase>().AnyAsync(f => f.NoticeKey == key && f.Status != "Rejected", ct);
    public async Task AddAsync(TrafficFineCase fine, CancellationToken ct) => await db.Set<TrafficFineCase>().AddAsync(fine, ct);
    public Task<DateTime?> GetConfirmedPickupAtAsync(long id, CancellationToken ct)
        => db.BookingStatusHistory.Where(h => h.BookingId == id && h.ToStatus == "InProgress")
            .OrderBy(h => h.CreatedAt).Select(h => (DateTime?)h.CreatedAt).FirstOrDefaultAsync(ct);
    public Task<List<TrafficFineCase>> GetReminderBatchAsync(DateTime through, long afterId, int limit, CancellationToken ct)
        => db.Set<TrafficFineCase>().Where(f => f.Id > afterId && f.VerifiedAt != null && f.DueAt <= through
            && (f.Status == "AwaitingCustomerResponse" || f.Status == "AwaitingPayment" || f.Status == "ResponsibilityDisputed" || f.Status == "PaymentProofSubmitted"))
            .OrderBy(f => f.Id).Take(limit).ToListAsync(ct);
}
