using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public class FeeReceivableRepository : IFeeReceivableRepository
{
    private readonly AppDbContext _ctx;

    public FeeReceivableRepository(AppDbContext ctx)
    {
        _ctx = ctx;
    }

    public async Task<BookingFeeReceivable?> GetByBookingAsync(long bookingId, CancellationToken ct = default)
        => await _ctx.BookingFeeReceivables.FirstOrDefaultAsync(r => r.BookingId == bookingId, ct);

    public async Task<BookingFeeReceivable?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken ct = default)
        => await _ctx.BookingFeeReceivables.FirstOrDefaultAsync(r => r.IdempotencyKey == idempotencyKey, ct);

    public async Task<List<BookingFeeReceivablePayment>> GetPaymentsAsync(long feeReceivableId, CancellationToken ct = default)
        => await _ctx.BookingFeeReceivablePayments
            .Where(p => p.FeeReceivableId == feeReceivableId)
            .OrderBy(p => p.Id)
            .ToListAsync(ct);

    public async Task<bool> PaymentExistsAsync(string idempotencyKey, CancellationToken ct = default)
        => await _ctx.BookingFeeReceivablePayments.AnyAsync(p => p.IdempotencyKey == idempotencyKey, ct);

    public async Task<List<BookingFeeReceivable>> GetOutstandingByOwnerAsync(long ownerId, CancellationToken ct = default)
        => await _ctx.BookingFeeReceivables
            .Where(r => r.OwnerId == ownerId && r.AmountOutstanding > 0m
                && (r.Status == FeeReceivableStatus.Pending || r.Status == FeeReceivableStatus.PartiallyPaid))
            .OrderBy(r => r.Id)
            .ToListAsync(ct);

    public async Task AddAsync(BookingFeeReceivable receivable, CancellationToken ct = default)
        => await _ctx.BookingFeeReceivables.AddAsync(receivable, ct);

    public void Update(BookingFeeReceivable receivable)
        => _ctx.BookingFeeReceivables.Update(receivable);

    public async Task AddPaymentAsync(BookingFeeReceivablePayment payment, CancellationToken ct = default)
        => await _ctx.BookingFeeReceivablePayments.AddAsync(payment, ct);

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
        => await _ctx.SaveChangesAsync(ct);
}
