using MoveVN.Application.Common.Exceptions;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.ViolationReports;

public static class ViolationVehicleGuard
{
    public static void EnsureCanPublishOrBook(Vehicle vehicle)
    {
        if (vehicle.ModerationHoldReportId.HasValue)
            throw new ValidationException(["Xe đang bị hạn chế đăng do vi phạm. Cần Admin xem xét gỡ biện pháp trước khi mở lại hoặc đặt mới."]);
    }
}
