using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.DynamicPricing.Services;

public sealed class DynamicPricingService : IDynamicPricingService
{
    private static readonly TimeSpan DemandTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan DailyPriceTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan QuoteTtl = TimeSpan.FromMinutes(10);
    private static readonly string[] OccupyingStatuses = ["Pending", "Approved", "DepositPaid", "Confirmed", "InProgress"];

    private readonly IVehicleCatalogRepository _repository;
    private readonly IDynamicPricingCache _cache;
    private readonly IDynamicPricingAuditSink _auditSink;
    private readonly ILogger<DynamicPricingService> _logger;
    private readonly Dictionary<string, DemandCacheEntry> _requestDemandCache = new(StringComparer.Ordinal);

    public DynamicPricingService(
        IVehicleCatalogRepository repository,
        IDynamicPricingCache cache,
        IDynamicPricingAuditSink auditSink,
        ILogger<DynamicPricingService> logger)
    {
        _repository = repository;
        _cache = cache;
        _auditSink = auditSink;
        _logger = logger;
    }

    public async Task<PricingQuoteResponse> CreateQuoteAsync(
        long vehicleId,
        DateTime startDateTime,
        DateTime endDateTime,
        bool persistQuote = true,
        CancellationToken cancellationToken = default)
    {
        var startUtc = AsUtc(startDateTime);
        var endUtc = AsUtc(endDateTime);
        if (endUtc <= startUtc)
            throw new ValidationException(["Ngày trả phải sau ngày nhận."]);

        var rentalDays = Math.Max(1, (int)Math.Ceiling((endUtc - startUtc).TotalDays));
        var vehicle = await _repository.Vehicles.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == vehicleId, cancellationToken)
            ?? throw new NotFoundException("Xe không tồn tại.");
        if (vehicle.Status != VehicleStatus.Approved)
            throw new NotFoundException("Xe không tồn tại.");

        if (!vehicle.AreaId.HasValue)
            throw new ValidationException(["Xe chưa được cấu hình khu vực giá."]);

        var pricing = await _repository.VehiclePricings.AsNoTracking()
            .FirstOrDefaultAsync(x => x.VehicleId == vehicleId, cancellationToken);
        var area = await _repository.Areas.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == vehicle.AreaId.Value, cancellationToken)
            ?? throw new ValidationException(["Khu vực của xe không tồn tại."]);
        var region = await _repository.PricingRegions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == area.PricingRegionId && x.IsActive, cancellationToken)
            ?? throw new ValidationException(["Vùng giá của xe chưa hoạt động."]);
        var modelPricing = await _repository.VehicleModelPricings.AsNoTracking()
            .FirstOrDefaultAsync(x => x.ModelId == vehicle.ModelId && x.IsActive, cancellationToken)
            ?? throw new ValidationException(["Dòng xe chưa được cấu hình khung giá."]);

        var regionalMin = Math.Round(modelPricing.SuggestedMinPrice * region.Coefficient, 2);
        var regionalBase = Math.Round(modelPricing.BasePrice * region.Coefficient, 2);
        var regionalMax = Math.Round(modelPricing.SuggestedMaxPrice * region.Coefficient, 2);

        var isAuto = string.Equals(pricing?.PricingMode, PricingModes.Auto, StringComparison.OrdinalIgnoreCase);
        var basePrice = isAuto
            ? regionalBase
            : pricing?.FixedPricePerDay ?? vehicle.PricePerDay;
        var minPrice = isAuto ? pricing?.AutoMinPrice ?? regionalMin : regionalMin;
        var maxPrice = isAuto ? pricing?.AutoMaxPrice ?? regionalMax : regionalMax;

        if (isAuto && (minPrice < regionalMin || maxPrice > regionalMax || minPrice > maxPrice))
            throw new ValidationException(["Khoảng giá Auto phải nằm trong khung giá khu vực."]);

        var rentalDates = Enumerable.Range(0, rentalDays)
            .Select(offset => DateOnly.FromDateTime(startUtc).AddDays(offset))
            .ToList();
        var firstDate = rentalDates[0];
        var lastDate = rentalDates[^1];

        var rules = await _repository.PricingRules.AsNoTracking()
            .Where(x => x.IsActive
                && x.StartDate.HasValue && x.EndDate.HasValue
                && x.StartDate <= lastDate && x.EndDate >= firstDate
                && (x.PricingRegionId == null || x.PricingRegionId == region.Id))
            .ToListAsync(cancellationToken);
        var idleDaysByDate = await GetIdleDaysByDateAsync(vehicle, rentalDates, cancellationToken);

        var dailyPrices = new List<DailyPriceResponse>(rentalDays);
        foreach (var rentalDate in rentalDates)
        {
            var dailyKey = DailyKey(vehicleId, rentalDate);
            var cached = await _cache.GetAsync<DailyPriceResponse>(dailyKey, cancellationToken);
            if (cached is not null)
            {
                dailyPrices.Add(cached);
                continue;
            }

            var matchingRules = rules
                .Where(x => x.StartDate <= rentalDate && x.EndDate >= rentalDate)
                .OrderByDescending(x => x.AdjustmentPercent)
                .ThenBy(x => x.Id)
                .ToList();
            var selectedRule = matchingRules.FirstOrDefault();
            var isWeekend = rentalDate.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var dateAdjustment = selectedRule is not null
                ? selectedRule.AdjustmentPercent / 100m
                : isWeekend ? 0.05m : 0m;

            var demand = await GetDemandAsync(area.Id, vehicle.VehicleType, rentalDate, cancellationToken);
            var idleDays = idleDaysByDate[rentalDate];
            var formula = DynamicPricingFormula.Calculate(
                basePrice,
                minPrice,
                maxPrice,
                dateAdjustment,
                demand.Rate,
                idleDays);

            var appliedRules = new List<string>();
            if (selectedRule is not null) appliedRules.Add(selectedRule.Name);
            else if (isWeekend) appliedRules.Add("Weekend");
            appliedRules.Add($"Demand {demand.Rate:P0}");
            if (formula.IdleAdjustment != 0m) appliedRules.Add($"Idle {idleDays} days");

            var day = new DailyPriceResponse
            {
                RentalDate = rentalDate,
                BasePrice = basePrice,
                DateAdjustment = dateAdjustment,
                DemandRate = demand.Rate,
                DemandAdjustment = formula.DemandAdjustment,
                IdleDays = idleDays,
                IdleAdjustment = formula.IdleAdjustment,
                TotalAdjustment = formula.TotalAdjustment,
                FinalMultiplier = formula.FinalMultiplier,
                FinalDailyPrice = formula.FinalDailyPrice,
                AppliedRuleNames = appliedRules,
            };
            dailyPrices.Add(day);
            await _cache.SetAsync(dailyKey, day, DailyPriceTtl, cancellationToken);
        }

        var total = dailyPrices.Sum(x => x.FinalDailyPrice);
        var quote = new PricingQuoteResponse
        {
            QuoteId = Guid.NewGuid().ToString("N"),
            VehicleId = vehicleId,
            StartDateTime = startUtc,
            EndDateTime = endUtc,
            DailyPrices = dailyPrices,
            TotalDynamicPrice = total,
            RentalDays = rentalDays,
            AverageDailyPrice = Math.Round(total / rentalDays, 0, MidpointRounding.AwayFromZero),
            ExpiresAt = DateTime.UtcNow.Add(QuoteTtl),
        };

        if (persistQuote)
            await _cache.SetAsync(QuoteKey(quote.QuoteId), quote, QuoteTtl, cancellationToken);

        await WriteAuditSafelyAsync(quote, area.Id, vehicle.VehicleType, cancellationToken);
        return quote;
    }

    public Task<PricingQuoteResponse?> GetQuoteAsync(string quoteId, CancellationToken cancellationToken = default)
        => string.IsNullOrWhiteSpace(quoteId)
            ? Task.FromResult<PricingQuoteResponse?>(null)
            : _cache.GetAsync<PricingQuoteResponse>(QuoteKey(quoteId.Trim()), cancellationToken);

    public async Task InvalidateAsync(
        long vehicleId,
        int? areaId,
        string vehicleType,
        DateTime startDateTime,
        DateTime endDateTime,
        CancellationToken cancellationToken = default)
    {
        var start = DateOnly.FromDateTime(startDateTime);
        var days = Math.Max(1, (int)Math.Ceiling((endDateTime - startDateTime).TotalDays));
        var keys = new List<string>();
        var affectedVehicleIds = areaId.HasValue
            ? await _repository.Vehicles.AsNoTracking()
                .Where(x => x.AreaId == areaId.Value && x.VehicleType == vehicleType)
                .Select(x => x.Id)
                .ToListAsync(cancellationToken)
            : [vehicleId];
        for (var offset = 0; offset < days; offset++)
        {
            var date = start.AddDays(offset);
            keys.AddRange(affectedVehicleIds.Select(id => DailyKey(id, date)));
            if (areaId.HasValue) keys.Add(DemandKey(areaId.Value, vehicleType, date));
        }
        await _cache.RemoveAsync(keys, cancellationToken);
        await _cache.RemoveByPrefixAsync($"pricing:v1:daily:{vehicleId}:", cancellationToken);
        await _cache.RemoveByPrefixAsync("pricing:v1:quote:", cancellationToken);
    }

    private async Task<(int Booked, int Total, decimal Rate)> GetDemandAsync(
        int areaId,
        string vehicleType,
        DateOnly rentalDate,
        CancellationToken cancellationToken)
    {
        var key = DemandKey(areaId, vehicleType, rentalDate);
        if (_requestDemandCache.TryGetValue(key, out var requestCached))
            return (requestCached.Booked, requestCached.Total, requestCached.Rate);
        var cached = await _cache.GetAsync<DemandCacheEntry>(key, cancellationToken);
        if (cached is not null)
        {
            _requestDemandCache[key] = cached;
            return (cached.Booked, cached.Total, cached.Rate);
        }

        var dayStart = rentalDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var dayEnd = dayStart.AddDays(1);
        var eligibleVehicleIds = _repository.Vehicles.AsNoTracking()
            .Where(v => v.Status == VehicleStatus.Approved
                && v.AreaId == areaId
                && v.VehicleType == vehicleType
                && !_repository.BlockedDates.Any(blocked => blocked.VehicleId == v.Id
                    && blocked.StartDate <= rentalDate && blocked.EndDate >= rentalDate))
            .Select(v => v.Id);

        var total = await eligibleVehicleIds.CountAsync(cancellationToken);
        var booked = total == 0 ? 0 : await _repository.Bookings.AsNoTracking()
            .Where(b => eligibleVehicleIds.Contains(b.VehicleId)
                && OccupyingStatuses.Contains(b.Status)
                && b.StartDate < dayEnd && b.EndDate > dayStart)
            .Select(b => b.VehicleId)
            .Distinct()
            .CountAsync(cancellationToken);
        var rate = total == 0 ? 0m : Math.Clamp((decimal)booked / total, 0m, 1m);

        var cacheEntry = new DemandCacheEntry(booked, total, rate);
        _requestDemandCache[key] = cacheEntry;
        await _cache.SetAsync(key, cacheEntry, DemandTtl, cancellationToken);
        await WriteDemandAuditSafelyAsync(areaId, vehicleType, rentalDate, booked, total, rate, cancellationToken);
        return (booked, total, rate);
    }

    private async Task<Dictionary<DateOnly, int>> GetIdleDaysByDateAsync(
        Vehicle vehicle,
        IReadOnlyCollection<DateOnly> rentalDates,
        CancellationToken cancellationToken)
    {
        var lastDayEnd = rentalDates.Max().AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var previousEnds = await _repository.Bookings.AsNoTracking()
            .Where(b => b.VehicleId == vehicle.Id
                && b.Status != "Cancelled" && b.Status != "Rejected"
                && b.EndDate <= lastDayEnd)
            .Select(b => b.EndDate)
            .ToListAsync(cancellationToken);

        var result = new Dictionary<DateOnly, int>();
        foreach (var rentalDate in rentalDates)
        {
            var dayStart = rentalDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var previousEnd = previousEnds.Where(end => end <= dayStart).DefaultIfEmpty().Max();
            var idleFrom = previousEnd == default ? vehicle.CreatedAt : previousEnd;
            result[rentalDate] = Math.Max(0, (int)Math.Floor((dayStart - AsUtc(idleFrom)).TotalDays));
        }
        return result;
    }

    private async Task WriteAuditSafelyAsync(PricingQuoteResponse quote, int areaId, string vehicleType, CancellationToken cancellationToken)
    {
        try { await _auditSink.WriteCalculationLogAsync(quote, areaId, vehicleType, cancellationToken: cancellationToken); }
        catch (Exception exception) { _logger.LogWarning(exception, "Could not write dynamic pricing calculation audit."); }
    }

    private async Task WriteDemandAuditSafelyAsync(int areaId, string vehicleType, DateOnly date, int booked, int total, decimal rate, CancellationToken cancellationToken)
    {
        try { await _auditSink.WriteDemandSnapshotAsync(areaId, vehicleType, date, booked, total, rate, cancellationToken); }
        catch (Exception exception) { _logger.LogWarning(exception, "Could not write demand snapshot audit."); }
    }

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private static string DemandKey(int areaId, string vehicleType, DateOnly date)
        => $"pricing:v1:demand:{areaId}:{vehicleType.ToLowerInvariant()}:{date:yyyy-MM-dd}";
    private static string DailyKey(long vehicleId, DateOnly date)
        => $"pricing:v1:daily:{vehicleId}:{date:yyyy-MM-dd}:1";
    private static string QuoteKey(string quoteId) => $"pricing:v1:quote:{quoteId}";

}
