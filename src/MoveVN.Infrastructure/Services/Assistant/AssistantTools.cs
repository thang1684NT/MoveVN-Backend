using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

using MoveVN.Application.Modules.Vehicles.Services;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class AssistantTools(AppDbContext db, IBookingService bookings, IPublicVehicleService vehicles) : IAssistantTools
{
    public async Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct)
    {
        if (call == null || call.Arguments.ValueKind != JsonValueKind.Object) throw Invalid();
        object result;
        switch (call.Name)
        {
            case "bookings.mine":
                Allow(call.Arguments, "page");
                var page = Integer(call.Arguments, "page") ?? 1;
                if (page < 1 || page > 1000) throw Invalid();
                var mine = await bookings.GetMyBookingsAsync(userId, new BookingListRequest { Page = (int)page, PageSize = 5 }, ct);
                result = new { items = mine.Items.Select(BookingCard), mine.TotalCount, page };
                break;
            case "bookings.detail":
            case "bookings.cancellationQuote":
                Allow(call.Arguments, "id");
                var bookingId = Id(call.Arguments);
                // GetByIdAsync does not enforce ownership itself; enforce it before reading details.
                var owned = await db.Bookings.AsNoTracking().AnyAsync(x => x.Id == bookingId && x.CustomerId == userId, ct);
                if (!owned) throw new AppException(ErrorCode.NOT_FOUND);
                result = call.Name == "bookings.detail" ? BookingCard(await bookings.GetByIdAsync(bookingId, userId, false, ct))
                    : new { id = bookingId, quote = await bookings.GetCancellationQuoteAsync(bookingId, userId, ct), observedAt = DateTime.UtcNow };
                break;
            case "promotions.list":
                Allow(call.Arguments);
                var now = DateTime.UtcNow;
                var promos = await db.Promotions.AsNoTracking()
                    .Where(p => p.IsActive && p.ApprovalStatus == "Approved" && p.StartAt <= now
                        && (!p.EndAt.HasValue || p.EndAt >= now) && p.UsageCount < p.MaxUsageCount)
                    .OrderByDescending(p => p.CreatedAt).Take(5).ToListAsync(ct);
                result = new
                {
                    items = promos.Select(p => new
                    {
                        id = p.Id, code = p.Code, name = p.Name,
                        description = p.Description != null && p.Description.Length > 300 ? p.Description[..300] : p.Description,
                        discountType = p.DiscountType, discountValue = p.DiscountValue,
                        maxDiscountAmount = p.MaxDiscountAmount, minOrderAmount = p.MinOrderAmount,
                        vehicleType = p.VehicleType, endAt = p.EndAt
                    }).ToList(),
                    totalCount = promos.Count,
                    lookupStatus = promos.Count == 0 ? "empty" : "success",
                    observedAt = now
                };
                break;
            case "vehicles.reviews":
                Allow(call.Arguments, "id");
                var reviewVehicleId = Id(call.Arguments);
                var reviewVehicleExists = await db.Vehicles.PublicListings().AsNoTracking()
                    .AnyAsync(x => x.Id == reviewVehicleId, ct);
                if (!reviewVehicleExists) throw new AppException(ErrorCode.NOT_FOUND);
                var reviews = await db.Reviews.AsNoTracking()
                    .Where(r => r.VehicleId == reviewVehicleId && r.IsPublic)
                    .OrderByDescending(r => r.CreatedAt).Take(5).ToListAsync(ct);
                result = new
                {
                    id = reviewVehicleId,
                    averageRating = reviews.Count == 0 ? 0 : Math.Round(reviews.Average(r => (double)r.Rating), 1),
                    totalCount = await db.Reviews.AsNoTracking().CountAsync(r => r.VehicleId == reviewVehicleId && r.IsPublic, ct),
                    items = reviews.Select(r => new
                    {
                        id = r.Id, vehicleId = reviewVehicleId, rating = (int)r.Rating,
                        comment = r.Comment != null && r.Comment.Length > 300 ? r.Comment[..300] : r.Comment,
                        createdAt = r.CreatedAt
                    }).ToList(),
                    lookupStatus = reviews.Count == 0 ? "empty" : "success",
                    observedAt = DateTime.UtcNow
                };
                break;
            case "vehicles.detail":
                Allow(call.Arguments, "id");
                var vehicle = await vehicles.GetVehicleDetailAsync(Id(call.Arguments), AssistantLanguage.Current, ct);
                var variant = vehicle.VariantId.HasValue ? await db.VehicleModelVariant.AsNoTracking().SingleOrDefaultAsync(x => x.Id == vehicle.VariantId, ct) : null;
                var licenseCode = variant?.RequiredLicenseClassId is int licenseId
                    ? await db.DriverLicenseClasses.AsNoTracking().Where(x => x.Id == licenseId).Select(x => x.Code).SingleOrDefaultAsync(ct) : null;
                result = new AssistantVehicleCard(vehicle.Id, vehicle.BrandName, vehicle.ModelName, vehicle.Year,
                    vehicle.VehicleType, vehicle.PricePerDay, vehicle.AreaName, vehicle.FeaturedImage)
                { Description = vehicle.Description, Features = vehicle.Features.Select(x => x.Name).ToList(),
                  SeatCount = vehicle.SeatCount ?? variant?.SeatCount, Transmission = vehicle.Transmission ?? variant?.Transmission,
                  FuelType = vehicle.FuelType ?? variant?.FuelType, VariantName = vehicle.VariantName ?? variant?.Name,
                  BodyType = vehicle.BodyType ?? variant?.BodyType, BikeType = vehicle.BikeType ?? variant?.BikeType,
                  EngineCapacity = vehicle.EngineCapacity ?? variant?.EngineCapacity, Drivetrain = variant?.Drivetrain,
                  RequiredLicenseClassId = variant?.RequiredLicenseClassId, RequiredLicenseClassCode = licenseCode };
                break;
            case "vehicles.search":
                Allow(call.Arguments, "keyword", "type", "province", "district", "priceFrom", "priceTo", "dailyPriceTo", "startDate", "endDate", "page", "seatCount", "transmission", "fuelType", "bodyType", "sortBy");
                var from = Money(call.Arguments, "priceFrom");
                var to = Money(call.Arguments, "priceTo");
                var dailyTo = Money(call.Arguments, "dailyPriceTo");
                var start = Date(call.Arguments, "startDate");
                var end = Date(call.Arguments, "endDate");
                if (from < 0 || to < 0 || dailyTo < 0 || (from.HasValue && to.HasValue && from > to)
                    || start.HasValue != end.HasValue || (start.HasValue && end <= start)) throw Invalid();
                // Translate the CUSTOMER budget constraint to the search price basis.
                // Only the pricing service may produce an actual rental quote.
                if (dailyTo.HasValue)
                {
                    var days = start.HasValue ? Math.Max(1, (decimal)Math.Ceiling((end!.Value - start.Value).TotalDays)) : 1;
                    var dailyBudget = dailyTo.Value * days;
                    to = to.HasValue ? Math.Min(to.Value, dailyBudget) : dailyBudget;
                    if (from.HasValue && from > to) throw Invalid();
                }
                var searchPage = Integer(call.Arguments, "page") ?? 1;
                if (searchPage is < 1 or > 1000) throw Invalid();
                var sort = Text(call.Arguments, "sortBy");
                if (sort is not (null or "price_asc" or "price_desc")) throw Invalid();
                var vehicleType = Text(call.Arguments, "type");
                if (vehicleType is not (null or "Car" or "Motorbike")) throw Invalid();
                var filters = new PublicVehicleAiSearchFilters { Type = vehicleType ?? "Car",
                    Province = Text(call.Arguments, "province"), PriceFrom = from, PriceTo = to,
                    StartDate = start, EndDate = end, SeatCount = Text(call.Arguments, "seatCount"),
                    Transmission = Text(call.Arguments, "transmission"), FuelType = Text(call.Arguments, "fuelType"),
                    District = Text(call.Arguments, "district"), BodyType = Text(call.Arguments, "bodyType") };
                var keyword = Text(call.Arguments, "keyword") ?? "";
                var semanticQuery = AssistantSearchContext.Query(AssistantTurnExecution.Current?.StateContext as ConversationState,
                    keyword, AssistantTurnExecution.Current?.LatestMessage ?? "");
                var search = await vehicles.SearchWithAiAsync(new PublicVehicleAiSearchRequest {
                    Query = keyword, SemanticQuery = semanticQuery.Length > 0 ? semanticQuery : null,
                    CurrentFilters = filters, FiltersAreAuthoritative = true,
                    Page = (int)searchPage, PageSize = 5, SortBy = sort }, ct);
                var items = search.Result.Items.Take(5).ToList();
                var isEnglish = AssistantLanguage.Current == "en";
                var featureNames = new Dictionary<long, List<string>>();
                if (items.Count > 0)
                {
                    var ids = items.Select(x => x.Id).ToList();
                    var rows = await db.VehicleFeatureMapping.AsNoTracking()
                        .Where(fm => ids.Contains(fm.VehicleId))
                        .Select(fm => new { fm.VehicleId, Name = isEnglish && fm.Feature!.NameEn != null ? fm.Feature!.NameEn : fm.Feature!.Name })
                        .ToListAsync(ct);
                    featureNames = rows.GroupBy(r => r.VehicleId).ToDictionary(g => g.Key, g => g.Select(r => r.Name ?? "").ToList());
                }
                var cards = new List<AssistantVehicleCard>();
                foreach (var x in items)
                {
                    cards.Add(new(x.Id, x.BrandName, x.ModelName, x.Year, x.VehicleType, x.PricePerDay, x.AreaName, x.FeaturedImage) {
                        TotalDynamicPrice = search.AppliedFilters.StartDate.HasValue ? x.TotalDynamicPrice : null,
                        RentalDays = search.AppliedFilters.StartDate.HasValue ? x.RentalDays : null,
                        SeatCount = x.SeatCount, Transmission = x.Transmission, FuelType = x.FuelType,
                        Features = featureNames.TryGetValue(x.Id, out var names) ? names : [] });
                }
                result = new AssistantVehicleSearchResult(cards, search.Result.TotalCount, (int)searchPage,
                    searchPage * 5 < search.Result.TotalCount, cards.Count == 0 ? "empty" : "success",
                    search.AiMatched ? "hybrid" : "keyword", search.AppliedFilters.StartDate.HasValue,
                    search.AppliedFilters.StartDate, search.AppliedFilters.EndDate, search.AppliedFilters, DateTime.UtcNow,
                    search.RelaxedFilters, search.FallbackReason);
                break;
            default: throw Invalid();
        }
        return new(call.Name, JsonSerializer.SerializeToElement(result, AssistantService.Json));
    }

    private static object BookingCard(BookingResponse x) => new { x.Id, x.BookingCode, x.VehicleId, x.VehicleName,
        x.VehicleImage, x.StartDate, x.EndDate, x.Status, x.TotalAmount, x.DepositAmount, observedAt = DateTime.UtcNow };
    private static AssistantProviderException Invalid() => new("AI_INVALID_TOOL");
    private static void Allow(JsonElement args, params string[] names)
    {
        var properties = args.EnumerateObject().ToList();
        if (properties.Any(x => !names.Contains(x.Name)) || properties.Select(x => x.Name).Distinct().Count() != properties.Count) throw Invalid();
    }
    private static long Id(JsonElement args) => Integer(args, "id") is > 0 and var id ? id : throw Invalid();
    private static long? Integer(JsonElement args, string key) => !args.TryGetProperty(key, out var value) ? null
        : value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : throw Invalid();
    private static string? Text(JsonElement args, string key) => !args.TryGetProperty(key, out var value) ? null
        : value.ValueKind == JsonValueKind.String && value.GetString()!.Length <= (key == "keyword" ? 2000 : 200) ? value.GetString() : throw Invalid();
    private static decimal? Money(JsonElement args, string key) => !args.TryGetProperty(key, out var value) ? null
        : value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) && number <= 1000000000 ? number : throw Invalid();
    private static DateTime? Date(JsonElement args, string key) => !args.TryGetProperty(key, out var value) ? null
        : value.ValueKind == JsonValueKind.String && value.TryGetDateTimeOffset(out var date) ? date.UtcDateTime : throw Invalid();
}
