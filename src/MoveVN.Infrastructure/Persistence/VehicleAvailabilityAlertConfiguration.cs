using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence;

internal static class VehicleAvailabilityAlertConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        var alert = builder.Entity<VehicleAvailabilityAlert>();
        alert.ToTable("VehicleAvailabilityAlerts", table =>
        {
            table.HasCheckConstraint("CK_AvailabilityAlert_Period", "end_date > start_date");
            table.HasCheckConstraint("CK_AvailabilityAlert_Status", "status IN ('Active', 'Notified', 'Cancelled', 'Expired', 'Booked')");
        });
        alert.Property(x => x.Status).HasMaxLength(20);
        alert.HasIndex(x => new { x.UserId, x.VehicleId, x.StartDate, x.EndDate })
            .IsUnique().HasFilter("status = 'Active'");
        alert.HasIndex(x => new { x.Status, x.Id });
        alert.HasIndex(x => new { x.UserId, x.CreatedAt });
        alert.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        alert.HasOne(x => x.Vehicle).WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Cascade);
    }
}
