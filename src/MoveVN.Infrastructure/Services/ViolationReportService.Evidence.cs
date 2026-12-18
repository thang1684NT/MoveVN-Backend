using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MongoDB.Bson;
using MoveVN.Application.Modules.Chats.DTOs;
using MoveVN.Application.Modules.ViolationReports;
using MoveVN.Domain.Entities;
using Npgsql;

namespace MoveVN.Infrastructure.Services;

public sealed partial class ViolationReportService
{
    private static VehicleAppeal? ReadAppeal(ViolationReport report)
        => report.AppealJson is { } json ? JsonSerializer.Deserialize<VehicleAppeal>(json) : null;

    private static ChatViolationEvidence? ReadChatEvidence(ViolationReport report)
        => report.ChatEvidenceJson is { } json ? JsonSerializer.Deserialize<ChatViolationEvidence>(json) : null;

    public async Task<ViolationDetail> CreateChatAsync(long actor, CreateChatViolationRequest request, CancellationToken ct)
    {
        var roles = await Roles(actor, ct);
        if (IsStaff(roles) || !roles.Intersect(["Customer", "Owner"]).Any())
            throw new ViolationException(403, "Chỉ thành viên cuộc trò chuyện được báo cáo tin nhắn.");
        if (chats is null || !ObjectId.TryParse(request.RoomId, out _) || !ObjectId.TryParse(request.MessageId, out _))
            throw new ViolationException(404, "Không tìm thấy tin nhắn.");
        var room = await chats.GetRoomByIdAsync(request.RoomId, ct);
        if (room is null || !room.Participants.Any(p => p.UserId == actor.ToString())
            || !long.TryParse(room.BookingId, out var bookingId))
            throw new ViolationException(404, "Không tìm thấy tin nhắn.");
        var message = await chats.GetMessageAsync(request.RoomId, request.MessageId, ct);
        if (message is null || message.IsDeleted || message.SenderId == actor.ToString()
            || !room.Participants.Any(p => p.UserId == message.SenderId))
            throw new ViolationException(404, "Không tìm thấy tin nhắn có thể báo cáo.");

        await ValidateTarget(actor, "Booking", bookingId, ct);
        var existing = await db.ViolationReports.AsNoTracking().Where(r => r.ReporterId == actor && r.ChatMessageId == message.Id)
            .Select(r => (Guid?)r.Id).SingleOrDefaultAsync(ct);
        if (existing.HasValue)
            return await GetAsync(existing.Value, actor, false, ct);

        var evidence = new ChatViolationEvidence(room.Id!, message.Id!, message.SenderId,
            message.Content, message.SentAt, message.Attachments.Count);
        return await CreateAsync(actor, new("Booking", bookingId, request.Reason, request.Description, []), evidence, ct);
    }

    public async Task<ChatImageFile> GetChatEvidenceImageAsync(Guid id, long actor, int index, CancellationToken ct)
    {
        if (!IsStaff(await Roles(actor, ct))) throw new ViolationException(403, "Không có quyền xem bằng chứng.");
        var report = await db.ViolationReports.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct);
        var evidence = report is null ? null : ReadChatEvidence(report);
        if (report is null || evidence is null || await Conflict(report, actor, ct)
            || chats is null || chatImages is null || index < 0 || index >= evidence.AttachmentCount)
            throw new ViolationException(404, "Không tìm thấy ảnh bằng chứng.");
        var message = await chats.GetMessageAsync(evidence.RoomId, evidence.MessageId, ct);
        if (message is null || index >= message.Attachments.Count || message.Attachments[index].PublicId is not { } publicId)
            throw new ViolationException(404, "Không tìm thấy ảnh bằng chứng.");
        var attachment = message.Attachments[index];
        if (attachment.Type is not ("image/jpeg" or "image/png" or "image/webp" or "image/gif"))
            throw new ViolationException(404, "Định dạng ảnh không còn được hỗ trợ.");
        return new(await chatImages.DownloadAsync(publicId, ct), attachment.Type, attachment.Name);
    }

    public async Task<VehicleRestriction?> GetVehicleRestrictionAsync(long actor, long vehicleId, CancellationToken ct)
    {
        await Roles(actor, ct);
        var vehicle = await GetOwnedVehicleAsync(actor, vehicleId, ct);
        var heldBy = vehicle.ModerationHoldReportId;
        var report = await db.ViolationReports.AsNoTracking()
            .Where(r => r.TargetType == "Vehicle" && r.TargetId == vehicleId && (r.Id == heldBy || r.AppealJson != null))
            .OrderByDescending(r => r.Id == heldBy).ThenByDescending(r => r.UpdatedAt).FirstOrDefaultAsync(ct);
        return report is null ? null : Restriction(vehicle, report);
    }

    public async Task<VehicleRestriction> SubmitVehicleAppealAsync(long actor, long vehicleId, SubmitVehicleAppealRequest request, CancellationToken ct)
    {
        await Roles(actor, ct);
        var reason = ViolationRules.Text(request.Reason, 20, 2000, "Nội dung giải trình");
        var evidence = ViolationRules.Evidence(request.EvidenceUrls);
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        VehicleRestriction result;
        try
        {
            var vehicle = await GetOwnedVehicleAsync(actor, vehicleId, ct);
            var report = await db.ViolationReports.SingleOrDefaultAsync(r => r.Id == vehicle.ModerationHoldReportId
                && r.TargetType == "Vehicle" && r.TargetId == vehicleId, ct);
            if (report is null || report.Version != request.Version || report.AppealJson != null)
                throw new ViolationException(409, "Hạn chế đã thay đổi hoặc đã có giải trình. Vui lòng tải lại.");
            var now = DateTime.UtcNow;
            report.AppealJson = JsonSerializer.Serialize(new VehicleAppeal("Pending", reason, evidence, now, null, null));
            report.AppealPending = true;
            report.UpdatedAt = now;
            report.Version = Guid.NewGuid();
            Event(report, actor, "VehicleAppealSubmitted", "Chủ xe đã gửi giải trình.", internalOnly: true);

            var admins = await (from membership in db.UserRoles
                                join role in db.Roles on membership.RoleId equals role.Id
                                join user in db.Users on membership.UserId equals user.Id
                                where role.Name == "Admin" && user.Status == "Active" && user.Id != actor
                                select user.Id).Distinct().ToListAsync(ct);
            foreach (var admin in admins)
                Notify(admin, "Có giải trình về tin xe bị hạn chế", report.TargetLabel, "/moderation/violations/" + report.Id);
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            result = Restriction(vehicle, report);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ViolationException(409, "Hồ sơ đã thay đổi. Vui lòng tải lại.");
        }
        catch (Exception ex) when (ex is PostgresException { SqlState: "40001" or "40P01" }
            || ex is DbUpdateException { InnerException: PostgresException { SqlState: "40001" or "40P01" } })
        {
            throw new ViolationException(409, "Hồ sơ đang được cập nhật. Vui lòng thử lại.");
        }
        await Publish(ct);
        return result;
    }

    private async Task<Vehicle> GetOwnedVehicleAsync(long actor, long vehicleId, CancellationToken ct)
        => await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(v => v.Id == vehicleId && v.OwnerId == actor, ct)
           ?? throw new ViolationException(404, "Không tìm thấy xe của bạn.");

    private static VehicleRestriction Restriction(Vehicle vehicle, ViolationReport report)
        => new(report.Id, report.Version, vehicle.RejectionReason, vehicle.ModerationHoldReportId == report.Id, ReadAppeal(report));
}
