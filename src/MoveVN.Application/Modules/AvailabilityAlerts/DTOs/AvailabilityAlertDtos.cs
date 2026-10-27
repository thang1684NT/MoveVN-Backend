using System.ComponentModel.DataAnnotations;

namespace MoveVN.Application.Modules.AvailabilityAlerts.DTOs;

public record RegisterAvailabilityAlertRequest(
    [Range(1, long.MaxValue)] long VehicleId, DateTime StartDate, DateTime EndDate);

public record AvailabilityAlertResponse(long Id, long VehicleId, string VehicleName, string LicensePlate,
    DateTime StartDate, DateTime EndDate, string Status, DateTime CreatedAt, DateTime? ClosedAt);

public record AvailabilityAlertRegistrationResponse(long Id, long VehicleId, DateTime StartDate,
    DateTime EndDate, string Status);
