using MongoDB.Bson;
using MongoDB.Driver;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services;

public sealed class DynamicPricingAuditSink : IDynamicPricingAuditSink
{
    private readonly MongoDbContext _context;

    public DynamicPricingAuditSink(MongoDbContext context)
    {
        _context = context;
    }

    public Task WriteDemandSnapshotAsync(
        int areaId,
        string vehicleType,
        DateOnly rentalDate,
        int bookedVehicleCount,
        int totalEligibleVehicleCount,
        decimal demandRate,
        CancellationToken cancellationToken = default)
        => _context.DemandSnapshots.InsertOneAsync(new DemandSnapshotDocument
        {
            AreaId = areaId,
            VehicleType = vehicleType,
            RentalDate = rentalDate,
            BookedVehicleCount = bookedVehicleCount,
            TotalEligibleVehicleCount = totalEligibleVehicleCount,
            DemandRate = demandRate,
            CalculatedAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
        }, cancellationToken: cancellationToken);

    public async Task WriteCalculationLogAsync(
        PricingQuoteResponse quote,
        int areaId,
        string vehicleType,
        long? bookingId = null,
        CancellationToken cancellationToken = default)
    {
        var documents = quote.DailyPrices.Select(day => new PricingCalculationLogDocument
        {
            QuoteId = quote.QuoteId,
            BookingId = bookingId,
            VehicleId = quote.VehicleId,
            AreaId = areaId,
            VehicleType = vehicleType,
            RentalDate = day.RentalDate,
            Input = new BsonDocument
            {
                ["basePrice"] = day.BasePrice,
                ["dateAdjustment"] = day.DateAdjustment,
                ["demandRate"] = day.DemandRate,
                ["idleDays"] = day.IdleDays,
            },
            Output = new BsonDocument
            {
                ["totalAdjustment"] = day.TotalAdjustment,
                ["finalMultiplier"] = day.FinalMultiplier,
                ["finalDailyPrice"] = day.FinalDailyPrice,
                ["appliedRuleNames"] = new BsonArray(day.AppliedRuleNames),
            },
            CreatedAt = DateTime.UtcNow,
        }).ToList();

        if (documents.Count > 0)
            await _context.PricingCalculationLogs.InsertManyAsync(documents, cancellationToken: cancellationToken);
    }
}

public sealed class NoOpDynamicPricingAuditSink : IDynamicPricingAuditSink
{
    public Task WriteDemandSnapshotAsync(int areaId, string vehicleType, DateOnly rentalDate, int bookedVehicleCount, int totalEligibleVehicleCount, decimal demandRate, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task WriteCalculationLogAsync(PricingQuoteResponse quote, int areaId, string vehicleType, long? bookingId = null, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
