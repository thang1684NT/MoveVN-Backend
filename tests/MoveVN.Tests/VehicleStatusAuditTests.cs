using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public class VehicleStatusAuditTests
{
    [Fact]
    public async Task Every_persisted_vehicle_status_transition_records_before_after_and_actor()
    {
        const string role = "Admin";
        const long actorId = 1;
        var auditContext = VehicleSubmissionTestData.AuditContext(role, actorId);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, auditContext);
        VehicleSubmissionTestData.SeedRecipients(db);
        var vehicle = new Vehicle { Id = 10, OwnerId = 20, LicensePlate = "59X1-12345", Status = VehicleStatus.Pending };
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        var statuses = new[] { "Pending", "Approved", "Hidden", "Approved", "Rejected", "Pending" };
        for (var i = 1; i < statuses.Length; i++)
        {
            vehicle.Status = statuses[i];
            if (vehicle.Status == VehicleStatus.Approved)
            {
                vehicle.ApprovedBy = actorId > 0 ? actorId : null;
                vehicle.ApprovedAt = DateTime.UtcNow;
            }
            await db.SaveChangesAsync();
            var logs = (await db.AuditOutboxEvents.OrderBy(e => e.Id).ToListAsync())
                .Select(e => JsonSerializer.Deserialize<AuditLogDocument>(e.Payload)!).ToList();
            Assert.Equal(i, logs.Count);
            var log = logs.Last();
            Assert.Equal("Vehicle.StatusChanged", log.Action);
            Assert.Equal("Vehicle", log.EntityType);
            Assert.Equal(10, log.EntityId);
            Assert.Equal(actorId > 0 ? actorId : (long?)null, log.ActorId);
            Assert.Equal(role, log.ActorRole);
            using var before = JsonDocument.Parse(log.OldValue!);
            using var after = JsonDocument.Parse(log.NewValue!);
            Assert.Equal(statuses[i - 1], before.RootElement.GetProperty("Status").GetString());
            Assert.Equal(statuses[i], after.RootElement.GetProperty("Status").GetString());
            Assert.True(after.RootElement.TryGetProperty("ApprovedBy", out _));
        }
        vehicle.Status = "Pending";
        await db.SaveChangesAsync();
        Assert.Equal(statuses.Length - 1, await db.AuditOutboxEvents.CountAsync());
    }
}
