using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class BookingPreflightService(AppDbContext db, IBookingRepository bookings)
{
    public async Task ValidateAsync(long vehicleId, long userId, CancellationToken ct, DateTime? rentalEndUtc = null)
    {
        var vehicle = await db.Vehicles.AsNoTracking().SingleAsync(v => v.Id == vehicleId, ct);
        MoveVN.Application.Modules.ViolationReports.ViolationVehicleGuard.EnsureCanPublishOrBook(vehicle);
        await bookings.EnsureAvailableAsync(new Booking { VehicleId = vehicleId, OwnerId = vehicle.OwnerId, CustomerId = userId }, ct);
        BookingEligibilityRules.EnsureVerifiedProfile(await db.CustomerProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, ct));
        var license = await db.CustomerDriverLicenses.AsNoTracking()
            .SingleOrDefaultAsync(l => l.UserId == userId && l.VehicleType == vehicle.VehicleType, ct);
        if (license == null) throw new ValidationException(["Bạn chưa xác thực giấy phép lái xe cho loại xe này."]);
        BookingEligibilityRules.EnsureLicenseNotExpired(license, rentalEndUtc);
        var variant = vehicle.VariantId.HasValue ? await db.VehicleModelVariant.AsNoTracking().SingleOrDefaultAsync(v => v.Id == vehicle.VariantId, ct) : null;
        if (variant?.RequiredLicenseClassId is int required && !await bookings.IsLicenseClassCompatibleAsync(license.LicenseClass ?? "", required, ct))
        {
            var code = await bookings.GetLicenseClassCodeByIdAsync(required, ct) ?? "phù hợp";
            if (!A1GrandfatherRule.IsEligible(license.LicenseClass, license.LicenseIssueDate, license.LicenseExpiryStatus,
                    code, A1GrandfatherRule.ParseEngineCc(variant.EngineCapacity)))
                throw new ValidationException(["Giấy phép lái xe chưa phù hợp với yêu cầu của xe."]);
        }
    }
}
