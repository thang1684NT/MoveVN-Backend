using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public sealed class DriverLicenseExpiryReminderService(
    AppDbContext db,
    INotificationService notifications,
    ILogger<DriverLicenseExpiryReminderService> logger)
{
    // Each expiry date gets at most one reminder in each window, including after restarts.
    public async Task SendRemindersAsync(CancellationToken ct, DateOnly? referenceDate = null)
    {
        var today = referenceDate ?? DriverLicenseExpiryRules.TodayVietnam();
        var until = today.AddDays(DriverLicenseExpiryRules.ExpiringSoonDays);
        long afterId = 0;
        while (true)
        {
            var batch = await db.CustomerDriverLicenses.AsNoTracking()
                .Where(x => x.Id > afterId && x.LicenseExpiryDate != null && x.LicenseExpiryDate <= until
                    && (x.LicenseExpiryStatus == null || x.LicenseExpiryStatus != "Unlimited")
                    && db.Users.Any(u => u.Id == x.UserId && u.Status == "Active"))
                .OrderBy(x => x.Id).Take(100).ToListAsync(ct);
            if (batch.Count == 0) return;
            foreach (var license in batch)
            {
                ct.ThrowIfCancellationRequested();
                var state = DriverLicenseExpiryRules.Evaluate(license.LicenseExpiryDate, license.LicenseExpiryStatus, today);
                if (state is not (DriverLicenseExpiryState.Expired or DriverLicenseExpiryState.ExpiringSoon)) continue;
                var days = DriverLicenseExpiryRules.DaysRemaining(license.LicenseExpiryDate, today)!.Value;
                var stage = days < 0 ? "expired" : days <= 1 ? "1" : days <= 7 ? "7" : "30";
                var date = DriverLicenseExpiryRules.FormatDate(license.LicenseExpiryDate);
                try
                {
                    await notifications.CreateAsync(new CreateNotificationRequest
                    {
                        UserId = license.UserId,
                        Type = "DriverLicenseExpiry",
                        Title = days < 0 ? "GPLX đã hết hạn" : "GPLX sắp hết hạn",
                        Body = days < 0
                            ? $"GPLX của bạn đã hết hạn ngày {date}. Vui lòng cập nhật GPLX mới trước khi đặt xe cho loại xe tương ứng."
                            : $"GPLX của bạn có giá trị đến {date}. Vui lòng gia hạn và cập nhật GPLX để tiếp tục đặt xe sau ngày này.",
                        Channel = "InApp",
                        DeduplicationKey = $"driver-license-expiry:{license.Id}:{license.LicenseExpiryDate:yyyyMMdd}:{stage}",
                        DataJson = JsonSerializer.Serialize(new
                        {
                            documentType = "DriverLicense",
                            vehicleType = license.VehicleType,
                            expiryDate = license.LicenseExpiryDate,
                            expiryState = state.ToString(),
                            daysUntilExpiry = days,
                            targetPath = $"/account/verification/drivers-license?vehicleType={license.VehicleType}",
                            action = "DriverLicenseExpiry"
                        })
                    }, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Cannot send expiry reminder for driver licence {LicenseId}", license.Id);
                }
            }
            afterId = batch[^1].Id;
        }
    }
}
