using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Vehicles.Services;

public static class PublicVehicleQuery
{
    public static IQueryable<Vehicle> PublicListings(this IQueryable<Vehicle> vehicles) =>
        vehicles.Where(v => v.Status == VehicleStatus.Approved && v.ModerationHoldReportId == null
            && v.Owner != null && v.Owner.Status == "Active");
}
