using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.SupportTickets.DTOs;
using MoveVN.Application.Modules.SupportTickets.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Api.Services;

public partial class BookingAutoCancelJob
{
    private async Task NotifyRestrictedBookingsAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var repo = services.GetRequiredService<IBookingRepository>();
        var notifications = services.GetRequiredService<INotificationService>();
        var support = services.GetRequiredService<ISupportTicketService>();
        var cutoff = DateTime.UtcNow.AddHours(24);
        var affected = await (
            from b in db.Bookings.AsNoTracking()
            join v in db.Vehicles on b.VehicleId equals v.Id
            join owner in db.Users on b.OwnerId equals owner.Id
            join customer in db.Users on b.CustomerId equals customer.Id
            where b.Status == "Pending" || b.Status == "Approved" || b.Status == "DepositPaid"
                || b.Status == "Confirmed" || b.Status == "InProgress" || b.Status == "Returning"
            where owner.Status != "Active" || customer.Status != "Active" || v.ModerationHoldReportId != null
                || v.Status == VehicleStatus.Pending || v.Status == VehicleStatus.Rejected
            orderby b.StartDate
            select b).ToListAsync(ct);

        foreach (var booking in affected)
        {
            try
            {
                var restriction = await repo.GetRestrictionAsync(booking, ct);
                if (restriction == BookingRestriction.None) continue;
                var before = booking.BeforeHandover();
                var customerNotice = BookingModerationNotifications.ForRestriction(booking, restriction, "customer");
                await notifications.CreateAsync(customerNotice, ct);
                await notifications.CreateAsync(BookingModerationNotifications.ForRestriction(booking, restriction, "owner"), ct);
                if ((!before || booking.StartDate <= cutoff) && !await repo.HasOpenSupportAsync(booking.Id, ct))
                {
                    await support.CreateAsync(new CreateSupportTicketRequest
                    {
                        BookingId = booking.Id, Category = "Booking", Priority = "Urgent",
                        Subject = before ? BookingModeration.PickupReviewTicketSubject : "Cần hỗ trợ trả xe",
                        Message = $"Hệ thống ghi nhận đơn {customerNotice.Body}"
                    }, restriction == BookingRestriction.Customer ? booking.OwnerId : booking.CustomerId, ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Failed to notify restriction for booking {BookingId}.", booking.Id);
            }
        }
    }
}
