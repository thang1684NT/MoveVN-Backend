using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Promotions.Interfaces;

public interface IFeeReceivableRepository
{
    Task<BookingFeeReceivable?> GetByBookingAsync(long bookingId, CancellationToken ct = default);
    Task<BookingFeeReceivable?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken ct = default);
    Task<List<BookingFeeReceivablePayment>> GetPaymentsAsync(long feeReceivableId, CancellationToken ct = default);
    Task<bool> PaymentExistsAsync(string idempotencyKey, CancellationToken ct = default);
    Task<List<BookingFeeReceivable>> GetOutstandingByOwnerAsync(long ownerId, CancellationToken ct = default);
    Task AddAsync(BookingFeeReceivable receivable, CancellationToken ct = default);
    void Update(BookingFeeReceivable receivable);
    Task AddPaymentAsync(BookingFeeReceivablePayment payment, CancellationToken ct = default);
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
