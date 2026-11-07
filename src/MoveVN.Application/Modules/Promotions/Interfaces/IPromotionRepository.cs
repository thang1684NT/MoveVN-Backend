using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Promotions.Interfaces;

public interface IPromotionRepository
{
    Task<Promotion?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<List<Promotion>> GetByIdsAsync(IEnumerable<long> ids, CancellationToken ct = default);
    Task<Promotion?> GetByCodeAsync(string code, CancellationToken ct = default);
    Task<List<Promotion>> GetListAsync(string? keyword, bool? isActive, int page, int pageSize, CancellationToken ct = default);
    Task<int> GetListCountAsync(string? keyword, bool? isActive, CancellationToken ct = default);
    Task<List<Promotion>> GetActivePromotionsAsync(DateTime now, CancellationToken ct = default);
    Task AddAsync(Promotion entity, CancellationToken ct = default);
    void Update(Promotion entity);
    void Remove(Promotion entity);
    Task<int> SaveChangesAsync(CancellationToken ct = default);

    Task<List<PromotionUsage>> GetUsagesAsync(long promotionId, CancellationToken ct = default);
    Task<List<PromotionUsage>> GetUsagesByBookingAsync(long bookingId, CancellationToken ct = default);
    Task AddUsageAsync(PromotionUsage usage, CancellationToken ct = default);

    /// <summary>
    /// Atomically consumes one quota unit: increments <c>UsageCount</c> only when
    /// it is still below <c>MaxUsageCount</c>. Returns false when the quota is
    /// exhausted so the caller can abort the booking transaction. Must be called
    /// inside the booking transaction (same DbContext) so a failed booking rolls
    /// the counter back.
    /// </summary>
    Task<bool> TryConsumeUsageAsync(long promotionId, CancellationToken ct = default);

    /// <summary>Live (not released) usages of one voucher by one customer.</summary>
    Task<int> CountActiveUsagesByUserAsync(long promotionId, long userId, CancellationToken ct = default);

    /// <summary>Số voucher bù trừ trả muộn (mã LRTN-*) đã cấp cho một khách kể từ mốc thời gian.</summary>
    Task<int> CountLrtnForCustomerSinceAsync(long customerId, DateTime since, CancellationToken ct = default);

    Task<Vehicle?> GetVehicleByIdAsync(long id, CancellationToken ct = default);
    Task<List<Promotion>> GetPendingForOwnerAsync(long ownerId, CancellationToken ct = default);
    Task<List<Promotion>> GetMyPromotionsAsync(long ownerId, CancellationToken ct = default);
}
