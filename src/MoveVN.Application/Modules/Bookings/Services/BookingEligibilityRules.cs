using MoveVN.Application.Common.Exceptions;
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
}
