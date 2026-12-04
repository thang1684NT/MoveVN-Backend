using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.Services;

public enum BookingRestriction
{
    None,
    Vehicle,
    Owner,
    Customer,
    ReviewRequired
}

public static class BookingModeration
{
    public const string PickupReviewTicketSubject = "Cần xử lý hạn chế trước giờ giao xe";

    public static BookingRestriction Evaluate(Vehicle vehicle, bool ownerActive, bool customerActive,
        bool verifiedForTrip, bool newBooking)
    {
        if (!ownerActive) return BookingRestriction.Owner;
        if (vehicle.ModerationHoldReportId.HasValue || vehicle.Status == VehicleStatus.Rejected
            || (newBooking && vehicle.Status != VehicleStatus.Approved))
            return BookingRestriction.Vehicle;
        if (vehicle.Status == VehicleStatus.Pending)
        {
            if (!string.IsNullOrWhiteSpace(vehicle.RejectionReason)) return BookingRestriction.Vehicle;
            if (!vehicle.ApprovedAt.HasValue || !verifiedForTrip) return BookingRestriction.ReviewRequired;
        }
        else if (vehicle.Status is not (VehicleStatus.Approved or VehicleStatus.Hidden))
            return BookingRestriction.ReviewRequired;
        return customerActive ? BookingRestriction.None : BookingRestriction.Customer;
    }

    public static bool BeforeHandover(this Booking booking) =>
        booking.Status is "Pending" or "Approved" or "DepositPaid" or "Confirmed";

    public static bool AllowsFullRefund(this BookingRestriction restriction) =>
        restriction is BookingRestriction.Vehicle or BookingRestriction.Owner;

    public static string? Message(this BookingRestriction restriction) => restriction switch
    {
        BookingRestriction.Vehicle => "Xe đang bị hạn chế giao nhận. Vui lòng liên hệ hỗ trợ.",
        BookingRestriction.Owner => "Chủ xe đang bị hạn chế hoạt động. Vui lòng liên hệ hỗ trợ.",
        BookingRestriction.Customer => "Tài khoản khách thuê đang bị hạn chế. Vui lòng liên hệ hỗ trợ.",
        BookingRestriction.ReviewRequired => "Hồ sơ xe cần nhân viên kiểm tra trước khi giao xe.",
        _ => null
    };

    public static async Task EnsureAvailableAsync(this IBookingRepository repository, Booking booking, CancellationToken ct)
    {
        var restriction = await repository.GetRestrictionAsync(booking, ct);
        if (restriction.Message() is string reason)
            throw new ValidationException([reason]);
    }
}
