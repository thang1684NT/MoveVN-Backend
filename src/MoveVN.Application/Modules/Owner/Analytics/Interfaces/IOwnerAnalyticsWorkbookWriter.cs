using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.Owner.Analytics;

public interface IOwnerAnalyticsWorkbookWriter
{
    byte[] Write(OwnerAnalyticsResponse report, long? vehicleId);
}
