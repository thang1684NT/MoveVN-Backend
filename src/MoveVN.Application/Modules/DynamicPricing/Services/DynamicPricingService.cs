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
    private static readonly string[] OccupyingStatuses = ["Pending", "Approved", "DepositPaid", "InProgress"];

    private readonly IVehicleCatalogRepository _repository;
    private readonly IDynamicPricingCache _cache;
    private readonly IDynamicPricingAuditSink _auditSink;
    private readonly ILogger<DynamicPricingService> _logger;
    private readonly Dictionary<string, DemandCacheEntry> _requestDemandCache = new(StringComparer.Ordinal);
    private readonly Dictionary<int, VehicleModelPricing?> _requestModelPricingCache = [];
    private readonly Dictionary<(int RegionId, DateOnly FirstDate, DateOnly LastDate), List<PricingRule>> _requestRulesCache = [];
    private bool _commitFreshness;

    public async Task<PricingQuoteResponse> CreateCommitQuoteAsync(long vehicleId, DateTime startDateTime,
        DateTime endDateTime, CancellationToken cancellationToken = default)
    {
        _requestDemandCache.Clear(); _requestModelPricingCache.Clear(); _requestRulesCache.Clear();
        _commitFreshness = true;
        try { return await CreateQuoteAsync(vehicleId, startDateTime, endDateTime, true, cancellationToken); }
        finally { _commitFreshness = false; }
    }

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

    private sealed record PriceBand(
        decimal BasePrice,
        decimal MinPrice,
        decimal MaxPrice,
        Area Area,
        PricingRegion Region,
        bool IsDynamic);

    /// <summary>
    /// Tính quote cho nhiều xe trong 1 lần gọi: gom load detail + idle bookings theo lô,
    /// tận dụng cache request/Redis sẵn có cho model pricing, rules và demand.
    /// Kết quả từng xe giống hệt <see cref="CreateQuoteAsync"/> (trừ QuoteId/ExpiresAt vốn ngẫu nhiên).
    /// Không đọc/ghi cache daily/quote (giống search preview với persistQuote: false).
    /// </summary>
    public async Task<IReadOnlyDictionary<long, PricingQuoteResponse>> CreateQuotesBulkAsync(
        IReadOnlyCollection<long> vehicleIds,
        DateTime startDateTime,
        DateTime endDateTime,
        CancellationToken cancellationToken = default)
    {
        var (startUtc, endUtc, rentalDays, rentalDates, firstDate, lastDate) = ResolveRentalRange(startDateTime, endDateTime);
        var quotes = new Dictionary<long, PricingQuoteResponse>();
        if (vehicleIds.Count == 0)
            return quotes;

        var vehicles = (await _repository.GetVehiclesWithDetailsByIdsAsync(vehicleIds, cancellationToken))
            .ToDictionary(v => v.Id);

        // Bulk dùng cho search/list: 1 xe lỗi config giá không được làm sập cả lô.
        // Xe lỗi -> fallback giá gốc để vẫn hiển thị, thay vì throw ValidationException.
        var prepared = new List<(Vehicle Vehicle, PriceBand Band)>(vehicleIds.Count);
        foreach (var vehicleId in vehicleIds)
        {
            if (!vehicles.TryGetValue(vehicleId, out var vehicle))
            {
                _logger.LogWarning("Skip pricing for missing vehicle {VehicleId}.", vehicleId);
                continue;
            }
            try
            {
                var band = await ResolvePriceBandAsync(vehicle, cancellationToken);
                prepared.Add((vehicle, band));
            }
            catch (ValidationException ex)
            {
                _logger.LogWarning("Skip dynamic pricing for vehicle {VehicleId}: {Errors}. Falling back to base price.",
                    vehicleId, string.Join("; ", ex.Errors));
                var fallback = vehicle.PricePerDay > 0m ? vehicle.PricePerDay : 0m;
                if (fallback <= 0m)
                    continue;
                var fallbackPrices = rentalDates
                    .Select(rentalDate => BuildFixedDailyPrice(fallback, rentalDate))
                    .ToList();
                quotes[vehicle.Id] = BuildQuote(vehicle.Id, startUtc, endUtc, rentalDays, fallbackPrices);
            }
            catch (NotFoundException)
            {
                _logger.LogWarning("Skip pricing for unavailable vehicle {VehicleId}.", vehicleId);
            }
        }

        var lastDayEnd = lastDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var idleEndsByVehicle = await _repository.GetBookingEndDatesByVehicleIdsAsync(vehicleIds, lastDayEnd, cancellationToken);

        // Prefetch demand cho mọi combo distinct (tận dụng cache request + Redis như bản lẻ).
        var combos = prepared
            .Where(p => p.Band.IsDynamic)
            .SelectMany(p => rentalDates.Select(d => (AreaId: p.Band.Area.Id, p.Vehicle.VehicleType, Date: d)))
            .Distinct()
            .ToList();
        // Prefetch demand cho mọi combo distinct: đọc Redis song song (HttpClient thread-safe),
        // combo nào hụt mới tính lại nối tiếp (DbContext không thread-safe).
        await PrefetchDemandCacheAsync(combos, cancellationToken);
        var demands = new Dictionary<(int AreaId, string VehicleType, DateOnly Date), (int Booked, int Total, decimal Rate)>();
        foreach (var combo in combos)
        {
            var key = DemandKey(combo.AreaId, combo.VehicleType, combo.Date);
            if (_requestDemandCache.TryGetValue(key, out var hit))
                demands[combo] = (hit.Booked, hit.Total, hit.Rate);
            else
                demands[combo] = await ComputeAndStoreDemandAsync(
                    combo.AreaId, combo.VehicleType, combo.Date, key, cancellationToken);
        }

        foreach (var (vehicle, band) in prepared)
        {
            if (!band.IsDynamic)
            {
                var fixedDailyPrices = rentalDates
                    .Select(rentalDate => BuildFixedDailyPrice(band.BasePrice, rentalDate))
                    .ToList();
                quotes[vehicle.Id] = BuildQuote(vehicle.Id, startUtc, endUtc, rentalDays, fixedDailyPrices);
                continue;
            }

            var rules = await GetRulesAsync(band.Region.Id, firstDate, lastDate, cancellationToken);
            var idleDaysByDate = ComputeIdleDaysByDate(
                AsUtc(vehicle.CreatedAt),
                idleEndsByVehicle.GetValueOrDefault(vehicle.Id, []),
                rentalDates);
            var dailyPrices = new List<DailyPriceResponse>(rentalDays);
            foreach (var rentalDate in rentalDates)
            {
                var demand = demands[(band.Area.Id, vehicle.VehicleType, rentalDate)];
                dailyPrices.Add(BuildDailyPrice(
                    band.BasePrice, band.MinPrice, band.MaxPrice,
                    rules, demand, idleDaysByDate[rentalDate], rentalDate));
            }
            quotes[vehicle.Id] = BuildQuote(vehicle.Id, startUtc, endUtc, rentalDays, dailyPrices);
        }

        return quotes;
    }

    private static (DateTime StartUtc, DateTime EndUtc, int RentalDays, List<DateOnly> RentalDates, DateOnly FirstDate, DateOnly LastDate) ResolveRentalRange(
        DateTime startDateTime,
        DateTime endDateTime)
    {
        var startUtc = MoveVN.Application.Common.Helpers.RentalAvailabilityRules.InputToUtc(startDateTime);
        var endUtc = MoveVN.Application.Common.Helpers.RentalAvailabilityRules.InputToUtc(endDateTime);
        if (endUtc <= startUtc)
            throw new ValidationException(["Ngày trả phải sau ngày nhận."]);

        var rentalDays = Math.Max(1, (int)Math.Ceiling((endUtc - startUtc).TotalDays));
        var rentalDates = Enumerable.Range(0, rentalDays)
            .Select(offset => MoveVN.Application.Common.Helpers.RentalAvailabilityRules.VietnamDate(startUtc).AddDays(offset))
            .ToList();
        return (startUtc, endUtc, rentalDays, rentalDates, rentalDates[0], rentalDates[^1]);
    }

    private async Task<PriceBand> ResolvePriceBandAsync(Vehicle vehicle, CancellationToken cancellationToken)
    {
        if (vehicle.Status != VehicleStatus.Approved)
            throw new NotFoundException("Xe không tồn tại.");

        if (!vehicle.AreaId.HasValue)
            throw new ValidationException(["Xe chưa được cấu hình khu vực giá."]);

        var pricing = vehicle.Pricing;
        var area = vehicle.Area
            ?? throw new ValidationException(["Khu vực của xe không tồn tại."]);
        var region = area.PricingRegion;
        if (region is null || !region.IsActive)
            throw new ValidationException(["Vùng giá của xe chưa hoạt động."]);
        var isAuto = string.Equals(pricing?.PricingMode, PricingModes.Auto, StringComparison.OrdinalIgnoreCase);
        if (!isAuto)
        {
            var fixedPrice = pricing?.FixedPricePerDay ?? vehicle.PricePerDay;
            if (fixedPrice <= 0m)
                throw new ValidationException(["Fixed price must be greater than 0."]);

            return new PriceBand(fixedPrice, fixedPrice, fixedPrice, area, region, IsDynamic: false);
        }

        var modelPricing = await GetModelPricingAsync(vehicle.ModelId, cancellationToken)
            ?? throw new ValidationException(["Dòng xe chưa được cấu hình khung giá."]);

        var regionalMin = Math.Round(modelPricing.SuggestedMinPrice * region.Coefficient, 2);
        var regionalBase = Math.Round(modelPricing.BasePrice * region.Coefficient, 2);
        var regionalMax = Math.Round(modelPricing.SuggestedMaxPrice * region.Coefficient, 2);

        var basePrice = regionalBase;
        var minPrice = pricing?.AutoMinPrice ?? regionalMin;
        var maxPrice = pricing?.AutoMaxPrice ?? regionalMax;

        if (isAuto && (minPrice < regionalMin || maxPrice > regionalMax || minPrice > maxPrice))
            throw new ValidationException(["Khoảng giá Auto phải nằm trong khung giá khu vực."]);

        return new PriceBand(basePrice, minPrice, maxPrice, area, region, IsDynamic: true);
    }

    private static Dictionary<DateOnly, int> ComputeIdleDaysByDate(
        DateTime createdAtUtc,
        List<DateTime> previousEnds,
        IReadOnlyCollection<DateOnly> rentalDates)
    {
        var result = new Dictionary<DateOnly, int>();
        foreach (var rentalDate in rentalDates)
        {
            var dayStart = rentalDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var previousEnd = previousEnds.Where(end => end <= dayStart).DefaultIfEmpty().Max();
            var idleFrom = previousEnd == default ? createdAtUtc : previousEnd;
            result[rentalDate] = Math.Max(0, (int)Math.Floor((dayStart - AsUtc(idleFrom)).TotalDays));
        }
        return result;
    }

    private static DailyPriceResponse BuildDailyPrice(
        decimal basePrice,
        decimal minPrice,
        decimal maxPrice,
        IReadOnlyList<PricingRule> rules,
        (int Booked, int Total, decimal Rate) demand,
        int idleDays,
        DateOnly rentalDate)
    {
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

        return new DailyPriceResponse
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
    }

    private static DailyPriceResponse BuildFixedDailyPrice(decimal fixedPrice, DateOnly rentalDate)
        => new()
        {
            RentalDate = rentalDate,
            BasePrice = fixedPrice,
            DateAdjustment = 0m,
            DemandRate = 0m,
            DemandAdjustment = 0m,
            IdleDays = 0,
            IdleAdjustment = 0m,
            TotalAdjustment = 0m,
            FinalMultiplier = 1m,
            FinalDailyPrice = Math.Round(fixedPrice, 0, MidpointRounding.AwayFromZero),
            AppliedRuleNames = ["Fixed price"],
        };

    private static PricingQuoteResponse BuildQuote(
        long vehicleId,
        DateTime startUtc,
        DateTime endUtc,
        int rentalDays,
        List<DailyPriceResponse> dailyPrices)
    {
        var total = dailyPrices.Sum(x => x.FinalDailyPrice);
        return new PricingQuoteResponse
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
    }

    public async Task<PricingQuoteResponse> CreateQuoteAsync(
        long vehicleId,
        DateTime startDateTime,
        DateTime endDateTime,
        bool persistQuote = true,
        CancellationToken cancellationToken = default)
    {
        var (startUtc, endUtc, rentalDays, rentalDates, firstDate, lastDate) = ResolveRentalRange(startDateTime, endDateTime);
        // Load the vehicle, its pricing, area and pricing region in one query. Public
        // search calculates several cards in the same request, so avoiding four
        // separate round-trips per vehicle has a large impact on response time.
        var vehicle = await _repository.GetVehicleWithDetailsByIdAsync(vehicleId, cancellationToken)
            ?? throw new NotFoundException("Xe không tồn tại.");
        var band = await ResolvePriceBandAsync(vehicle, cancellationToken);
        var (basePrice, minPrice, maxPrice, area, region, _) = band;

        if (!band.IsDynamic)
        {
            var fixedDailyPrices = rentalDates
                .Select(rentalDate => BuildFixedDailyPrice(basePrice, rentalDate))
                .ToList();
            var fixedQuote = BuildQuote(vehicleId, startUtc, endUtc, rentalDays, fixedDailyPrices);

            if (persistQuote)
            {
                await _cache.SetAsync(QuoteKey(fixedQuote.QuoteId), fixedQuote, QuoteTtl, cancellationToken);
                await WriteAuditSafelyAsync(fixedQuote, area.Id, vehicle.VehicleType, cancellationToken);
            }

            return fixedQuote;
        }

        var rules = await GetRulesAsync(region.Id, firstDate, lastDate, cancellationToken);
        var idleDaysByDate = await GetIdleDaysByDateAsync(vehicle, rentalDates, cancellationToken);

        var dailyPrices = new List<DailyPriceResponse>(rentalDays);
        foreach (var rentalDate in rentalDates)
        {
            var dailyKey = DailyKey(vehicleId, rentalDate);
            // Search-result quotes are short-lived previews. Avoid two remote cache
            // requests per vehicle/day; the formula is cheaper than that network I/O.
            // Persisted detail/booking quotes continue to use the shared cache.
            var cached = persistQuote && !_commitFreshness
                ? await _cache.GetAsync<DailyPriceResponse>(dailyKey, cancellationToken)
                : null;
            if (cached is not null)
            {
                dailyPrices.Add(cached);
                continue;
            }

            var demand = await GetDemandAsync(area.Id, vehicle.VehicleType, rentalDate, cancellationToken);
            var day = BuildDailyPrice(
                basePrice, minPrice, maxPrice,
                rules, demand, idleDaysByDate[rentalDate], rentalDate);
            dailyPrices.Add(day);
            if (persistQuote)
                await _cache.SetAsync(dailyKey, day, DailyPriceTtl, cancellationToken);
        }

        var quote = BuildQuote(vehicleId, startUtc, endUtc, rentalDays, dailyPrices);

        if (persistQuote)
        {
            await _cache.SetAsync(QuoteKey(quote.QuoteId), quote, QuoteTtl, cancellationToken);
            await WriteAuditSafelyAsync(quote, area.Id, vehicle.VehicleType, cancellationToken);
        }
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
        var cached = _commitFreshness ? null : await _cache.GetAsync<DemandCacheEntry>(key, cancellationToken);
        if (cached is not null)
        {
            _requestDemandCache[key] = cached;
            return (cached.Booked, cached.Total, cached.Rate);
        }

        return await ComputeAndStoreDemandAsync(areaId, vehicleType, rentalDate, key, cancellationToken);
    }

    /// <summary>
    /// Đọc trước cache Redis cho nhiều combo cùng lúc. HttpClient thread-safe nên chạy
    /// song song được; DbContext thì không — phần tính lại khi hụt cache vẫn giữ nối tiếp.
    /// </summary>
    private async Task PrefetchDemandCacheAsync(
        IEnumerable<(int AreaId, string VehicleType, DateOnly Date)> combos,
        CancellationToken cancellationToken)
    {
        var tasks = combos.Select(async combo =>
        {
            var key = DemandKey(combo.AreaId, combo.VehicleType, combo.Date);
            lock (_requestDemandCache)
            {
                if (_requestDemandCache.ContainsKey(key))
                    return;
            }
            DemandCacheEntry? cached = null;
            try
            {
                cached = await _cache.GetAsync<DemandCacheEntry>(key, cancellationToken);
            }
            catch
            {
                cached = null;
            }
            if (cached is not null)
            {
                lock (_requestDemandCache)
                {
                    _requestDemandCache[key] = cached;
                }
            }
        });
        await Task.WhenAll(tasks);
    }

    private async Task<(int Booked, int Total, decimal Rate)> ComputeAndStoreDemandAsync(
        int areaId,
        string vehicleType,
        DateOnly rentalDate,
        string key,
        CancellationToken cancellationToken)
    {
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
        // Audit chỉ để theo dõi, không ảnh hưởng giá → chạy nền, request không chờ.
        _ = WriteDemandAuditSafelyAsync(areaId, vehicleType, rentalDate, booked, total, rate, cancellationToken);
        return (booked, total, rate);
    }

    private async Task<Dictionary<DateOnly, int>> GetIdleDaysByDateAsync(
        Vehicle vehicle,
        IReadOnlyCollection<DateOnly> rentalDates,
        CancellationToken cancellationToken)
    {
        var lastDayEnd = rentalDates.Max().AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var previousEnds = (await _repository.GetBookingEndDatesByVehicleIdsAsync([vehicle.Id], lastDayEnd, cancellationToken))
            .GetValueOrDefault(vehicle.Id, []);
        return ComputeIdleDaysByDate(AsUtc(vehicle.CreatedAt), previousEnds, rentalDates);
    }

    private async Task<VehicleModelPricing?> GetModelPricingAsync(int modelId, CancellationToken cancellationToken)
    {
        if (_requestModelPricingCache.TryGetValue(modelId, out var cached))
            return cached;

        var pricing = await _repository.GetActiveVehicleModelPricingByModelIdAsync(modelId, cancellationToken);
        _requestModelPricingCache[modelId] = pricing;
        return pricing;
    }

    private async Task<List<PricingRule>> GetRulesAsync(
        int regionId,
        DateOnly firstDate,
        DateOnly lastDate,
        CancellationToken cancellationToken)
    {
        var key = (regionId, firstDate, lastDate);
        if (_requestRulesCache.TryGetValue(key, out var cached))
            return cached;

        var rules = await _repository.PricingRules.AsNoTracking()
            .Where(x => x.IsActive
                && x.StartDate.HasValue && x.EndDate.HasValue
                && x.StartDate <= lastDate && x.EndDate >= firstDate
                && (x.PricingRegionId == null || x.PricingRegionId == regionId))
            .ToListAsync(cancellationToken);
        _requestRulesCache[key] = rules;
        return rules;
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
