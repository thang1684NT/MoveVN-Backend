using MoveVN.Application.Common.Models;

namespace MoveVN.Application.Modules.ViolationReports;

public sealed class ViolationException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}
public sealed record CreateViolationRequest(string TargetType, long TargetId, string Reason, string Description, List<string>? EvidenceUrls);
public sealed record ChangeViolationRequest(Guid Version, string Action, string? Note, string? Resolution);
public sealed record CreateChatViolationRequest(string RoomId, string MessageId, string Reason, string Description);
public sealed record SubmitVehicleAppealRequest(Guid Version, string Reason, List<string>? EvidenceUrls);
public sealed record VehicleAppeal(string Status, string Reason, List<string> EvidenceUrls, DateTime RequestedAt,
    string? Resolution, DateTime? DecidedAt);
public sealed record VehicleRestriction(Guid ReportId, Guid Version, string? RestrictionReason, bool IsHeld, VehicleAppeal? Appeal);
public sealed record ChatViolationEvidence(string RoomId, string MessageId, string SenderId, string? Content,
    DateTime SentAt, int AttachmentCount);
public sealed class ViolationQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public string? Status { get; set; }
    public string? TargetType { get; set; }
    public string? Keyword { get; set; }
    public bool Mine { get; set; }
    public bool Unassigned { get; set; }
    public bool PendingAppeal { get; set; }
}
public sealed record ViolationOption(string Code, string Label, string[] TargetTypes);
public sealed record ViolationListItem(Guid Id, string TargetType, long TargetId, string TargetLabel,
    string Reason, string Status, long? AssignedTo, string? AssigneeName, DateTime CreatedAt, DateTime UpdatedAt,
    bool PendingAppeal = false);
public sealed record ViolationEventDto(long Id, string Action, string Note, bool Internal, string ActorName, DateTime CreatedAt);
public sealed record ViolationDetail(Guid Id, long ReporterId, string? ReporterName, string TargetType, long TargetId,
    string TargetLabel, string? TargetSnapshot, string Reason, string Description, List<string> EvidenceUrls,
    string Status, long? AssignedTo, string? AssigneeName, string? Decision, string? Resolution,
    DateTime CreatedAt, DateTime UpdatedAt, DateTime? ClosedAt, Guid Version, string[] AllowedActions, List<ViolationEventDto> History,
    VehicleAppeal? Appeal = null, ChatViolationEvidence? ChatEvidence = null);
public interface IViolationReportService
{
    Task<PagedResult<ViolationListItem>> ListAsync(long actor, bool staff, ViolationQuery query, CancellationToken ct);
    Task<ViolationDetail> GetAsync(Guid id, long actor, bool staff, CancellationToken ct);
    Task<ViolationDetail> CreateAsync(long actor, CreateViolationRequest request, CancellationToken ct);
    Task<ViolationDetail> CreateChatAsync(long actor, CreateChatViolationRequest request, CancellationToken ct);
    Task<VehicleRestriction?> GetVehicleRestrictionAsync(long actor, long vehicleId, CancellationToken ct);
    Task<VehicleRestriction> SubmitVehicleAppealAsync(long actor, long vehicleId, SubmitVehicleAppealRequest request, CancellationToken ct);
    Task<MoveVN.Application.Modules.Chats.DTOs.ChatImageFile> GetChatEvidenceImageAsync(Guid id, long actor, int index, CancellationToken ct);
    Task<ViolationDetail> ChangeAsync(Guid id, long actor, ChangeViolationRequest request, CancellationToken ct);
    Task<string> UploadAsync(long actor, Stream stream, string fileName, CancellationToken ct);
}

public static class ViolationRules
{
    public static readonly string[] Types = ["User", "Vehicle", "Booking"];
    public static readonly string[] Statuses = ["Open", "InReview", "Resolved", "Rejected"];
    public static readonly ViolationOption[] Reasons =
    [
        new("Fraud", "Có dấu hiệu lừa đảo", Types),
        new("Harassment", "Quấy rối / ngôn từ không phù hợp", ["User", "Booking"]),
        new("FalseInformation", "Thông tin sai lệch / giả mạo", ["User", "Vehicle"]),
        new("UnsafeVehicle", "Xe không an toàn / không đúng mô tả", ["Vehicle", "Booking"]),
        new("OffPlatform", "Yêu cầu giao dịch ngoài nền tảng", Types),
        new("BookingMisconduct", "Vi phạm thỏa thuận chuyến đi", ["Booking"]),
        new("Other", "Vi phạm khác", Types)
    ];
    public static string Text(string? value, int min, int max, string field)
    {
        var text = value?.Trim() ?? "";
        if (text.Length < min || text.Length > max)
            throw new ViolationException(400, $"{field} phải có từ {min} đến {max} ký tự.");
        return text;
    }
    public static List<string> Evidence(List<string>? values)
    {
        values ??= [];
        if (values.Count > 5) throw new ViolationException(400, "Tối đa 5 bằng chứng.");
        return values.Select(x =>
        {
            var url = x?.Trim() ?? "";
            if (url.Length > 2000 || !Uri.TryCreate(url, UriKind.Absolute, out var parsed)
                || parsed.Scheme != "https" || parsed.UserInfo.Length > 0 || Uri.CheckHostName(parsed.Host) != UriHostNameType.Dns
                || !parsed.Host.Contains('.') || parsed.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
                throw new ViolationException(400, "Bằng chứng phải là liên kết HTTPS hợp lệ.");
            return url;
        }).Distinct().ToList();
    }
}
