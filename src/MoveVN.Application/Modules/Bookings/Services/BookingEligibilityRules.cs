using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Helpers;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.Services;

public static class BookingEligibilityRules
{
    public static void EnsureVerifiedProfile(CustomerProfile? profile)
    {
        if (profile?.NationalIdVerified != true)
            throw new ValidationException(["Bạn cần xác thực CCCD trước khi đặt xe."]);
        if (!profile.DriverLicenseVerified)
            throw new ValidationException(["Bạn cần xác thực giấy phép lái xe trước khi đặt xe."]);
    }

    /// <summary>
    /// Chỉ chặn khi GPLX đã hết hạn thật sự hoặc sẽ hết hạn trước ngày trả xe.
    /// GPLX không thời hạn (A1/A/B1) hoặc chưa đọc được ngày hết hạn (Unknown)
    /// vẫn được đặt xe — Phase 2 không biến dữ liệu thiếu thành rào cản.
    /// </summary>
    public static void EnsureLicenseNotExpired(CustomerDriverLicense? license, DateTime? rentalEndUtc = null)
    {
        if (license is null)
            return;

        if (string.Equals(license.LicenseExpiryStatus, "Unlimited", StringComparison.OrdinalIgnoreCase)
            || string.Equals(license.LicenseExpiryStatus, "Unknown", StringComparison.OrdinalIgnoreCase)
            || !license.LicenseExpiryDate.HasValue)
            return;

        var today = DriverLicenseExpiryRules.TodayVietnam();
        var rentalEndDate = rentalEndUtc.HasValue
            ? RentalAvailabilityRules.VietnamDate(RentalAvailabilityRules.InputToUtc(rentalEndUtc.Value))
            : today;
        var requiredThrough = rentalEndDate > today ? rentalEndDate : today;
        if (license.LicenseExpiryDate.Value >= requiredThrough)
            return;

        var expired = license.LicenseExpiryDate.Value < today;
        var expiryText = DriverLicenseExpiryRules.FormatDate(license.LicenseExpiryDate);
        var message = expired
            ? $"Giấy phép lái xe của bạn đã hết hạn ngày {expiryText}. Vui lòng cập nhật GPLX mới trước khi đặt xe."
            : $"Giấy phép lái xe của bạn có giá trị đến {expiryText}, trước ngày trả xe {DriverLicenseExpiryRules.FormatDate(rentalEndDate)}. Vui lòng chọn ngày trả trong hạn hoặc cập nhật GPLX mới.";
        throw new AppException(ErrorCode.DRIVER_LICENSE_EXPIRED, [message], data: new
        {
            vehicleType = license.VehicleType,
            expiryDate = license.LicenseExpiryDate,
            rentalEndDate = rentalEndUtc.HasValue ? rentalEndDate : (DateOnly?)null,
            reason = expired ? "Expired" : "ExpiresBeforeReturn",
            targetPath = $"/account/verification/drivers-license?vehicleType={license.VehicleType}"
        });
    }
}
