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
    /// Chỉ chặn khi GPLX đã hết hạn thật sự. GPLX không thời hạn (A1/A/B1)
    /// hoặc chưa đọc được ngày hết hạn (Unknown) vẫn được đặt xe — Phase 2
    /// không biến dữ liệu thiếu thành rào cản.
    /// </summary>
    public static void EnsureLicenseNotExpired(CustomerDriverLicense? license)
    {
        if (license is null)
            return;

        if (!DriverLicenseExpiryRules.IsExpired(license.LicenseExpiryDate, license.LicenseExpiryStatus))
            return;

        var expiredOn = DriverLicenseExpiryRules.FormatDate(license.LicenseExpiryDate);
        var suffix = string.IsNullOrWhiteSpace(expiredOn) ? string.Empty : $" (hết hạn ngày {expiredOn})";
        throw new AppException(ErrorCode.DRIVER_LICENSE_EXPIRED, [
            $"Giấy phép lái xe của bạn đã hết hạn{suffix}. Vui lòng cập nhật GPLX mới trước khi đặt xe."
        ], data: new
        {
            vehicleType = license.VehicleType,
            expiryDate = license.LicenseExpiryDate,
            targetPath = $"/account/verification/drivers-license?vehicleType={license.VehicleType}"
        });
    }
}
