using System.Text.Json;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Bookings.Services;

// All writes run inside the caller's booking/dispute transaction.
public class CheckoutReportService(IBookingRepository repo, IBookingWalletService wallet)
{
    public async Task ValidateAdjustmentAsync(long bookingId, CheckoutAdjustmentRequest request, CancellationToken ct)
    {
        var booking = await repo.GetByIdAsync(bookingId, ct) ?? throw new NotFoundException("Booking không tồn tại.");
        if (booking.Status is not ("Returning" or "Returned" or "Completed"))
            throw new ValidationException(["Booking chưa có thủ tục trả xe để điều chỉnh."]);
        var report = await repo.GetInspectionReportAsync(bookingId, "CheckOut", ct)
            ?? throw new ValidationException(["Không có biên bản checkout để điều chỉnh."]);
        EnsureVersion(report, request.ExpectedVersion);
        if (request.FinalLateReturnFee < 0m || request.FinalLateReturnFee != decimal.Truncate(request.FinalLateReturnFee))
            throw new ValidationException(["Phụ phí cuối cùng phải là số nguyên VND không âm."]);
        var term = (await repo.GetSurchargeTermsAsync(bookingId, ct)).FirstOrDefault(t => t.FeeType == "LateReturn");
        if (request.FinalLateReturnFee > 0m && term is null)
            throw new ValidationException(["Booking thiếu điều khoản phụ phí trả trễ; cần đối soát trước khi ra quyết định."]);
        if (term?.MaxAmount is decimal maximum && request.FinalLateReturnFee > maximum)
            throw new ValidationException(["Phụ phí cuối cùng vượt mức tối đa đã thỏa thuận."]);
        if (request.ActualReturnAt.HasValue) ValidateReturnAt(booking, request.ActualReturnAt.Value);
    }
    public static void ValidateDetails(int? km, bool damage, string? description, InspectionReport? checkIn)
    {
        if (km < 0) throw new ValidationException(["Số kilomet không được âm."]);
        if (checkIn?.OdometerKm is int initial && (!km.HasValue || km < initial))
            throw new ValidationException(["Cần nhập kilomet trả xe, không thấp hơn kilomet lúc nhận xe."]);
        if (damage && string.IsNullOrWhiteSpace(description))
            throw new ValidationException(["Cần mô tả hư hỏng khi biên bản có ghi nhận hư hỏng."]);
    }

    private static DateTime ValidateReturnAt(Booking booking, DateTime value)
    {
        var at = RentalAvailabilityRules.InputToUtc(value);
        if (at < booking.StartDate || at > DateTime.UtcNow)
            throw new ValidationException(["Giờ bàn giao phải nằm từ lúc bắt đầu thuê đến hiện tại."]);
        return at;
    }

    public static InspectionReportRevision Snapshot(InspectionReport report, decimal fee, long actor, string reason) => new()
    {
        InspectionReportId = report.Id, Version = report.Version, ChangedBy = actor, Reason = reason.Trim(),
        SnapshotJson = JsonSerializer.Serialize(new { report.ActualReturnAt, report.OdometerKm, report.FuelLevel,
            report.DamageNoted, report.DamageDescription, report.ReportPdfUrl, report.CustomerSignatureUrl,
            LateReturnFee = fee }), CreatedAt = DateTime.UtcNow
    };

    public async Task<InspectionReport> AmendAsync(Booking booking, long actor, AmendCheckoutRequest request, CancellationToken ct)
    {
        if (booking.OwnerId != actor) throw new ValidationException(["Chỉ chủ xe được sửa biên bản này."]);
        if (booking.Status != "Returning") throw new ValidationException(["Chỉ sửa biên bản trước khi khách xác nhận. Biên bản đã xác nhận cần xử lý qua tranh chấp."]);
        if (string.IsNullOrWhiteSpace(request.Reason)) throw new ValidationException(["Cần nhập lý do sửa biên bản."]);
        var report = await repo.GetInspectionReportAsync(booking.Id, "CheckOut", ct)
            ?? throw new NotFoundException("Chưa có biên bản trả xe.");
        EnsureVersion(report, request.ExpectedVersion);
        var checkIn = await repo.GetInspectionReportAsync(booking.Id, "CheckIn", ct);
        ValidateDetails(request.OdometerKm, request.DamageNoted, request.DamageDescription, checkIn);
        var at = ValidateReturnAt(booking, request.ActualReturnAt);
        var fees = await repo.GetSurchargesAsync(booking.Id, ct);
        if (fees.Any(f => f.FeeType == "LateReturn" && f.Status is "Charged" or "Unpaid"))
            throw new ValidationException(["Phụ phí đã xác nhận hoặc đã thu cần điều chỉnh qua tranh chấp."]);
        await EnsureOriginalSnapshotAsync(report, fees, ct);
        report.ActualReturnAt = at; report.OdometerKm = request.OdometerKm;
        report.FuelLevel = request.FuelLevel?.Trim(); report.DamageNoted = request.DamageNoted;
        report.DamageDescription = request.DamageNoted ? request.DamageDescription!.Trim() : null;
        report.ReportPdfUrl = null; report.CustomerSignatureUrl = null;
        var term = (await repo.GetSurchargeTermsAsync(booking.Id, ct)).FirstOrDefault(t => t.FeeType == "LateReturn");
        var result = term is null ? null : LateReturnSurchargeCalculator.Calculate(booking, at, term);
        var finalFee = Math.Round(result?.Amount ?? 0m, 0);
        await ReplaceFeesAsync(booking, fees, finalFee, 0m, request.Reason, ct);
        report.Version++;
        booking.UpdatedAt = DateTime.UtcNow; repo.Update(booking);
        await repo.AddInspectionRevisionAsync(Snapshot(report, finalFee, actor, request.Reason), ct);
        return report;
    }

    public async Task ApplyDecisionAsync(Booking booking, Dispute dispute, CheckoutAdjustmentRequest request, CancellationToken ct)
    {
        var report = await repo.GetInspectionReportAsync(booking.Id, "CheckOut", ct)
            ?? throw new ValidationException(["Không có biên bản checkout để điều chỉnh."]);
        EnsureVersion(report, request.ExpectedVersion);
        if (request.FinalLateReturnFee < 0m || request.FinalLateReturnFee != decimal.Truncate(request.FinalLateReturnFee))
            throw new ValidationException(["Phụ phí cuối cùng phải là số nguyên VND không âm."]);
        var term = (await repo.GetSurchargeTermsAsync(booking.Id, ct)).FirstOrDefault(t => t.FeeType == "LateReturn");
        if (term?.MaxAmount is decimal maximum && request.FinalLateReturnFee > maximum)
            throw new ValidationException(["Phụ phí cuối cùng vượt mức tối đa đã thỏa thuận trong booking."]);
        var fees = await repo.GetSurchargesAsync(booking.Id, ct);
        var paid = fees.Where(f => f.FeeType == "LateReturn" && f.Status == "Charged").Sum(f => f.Amount);
        await EnsureOriginalSnapshotAsync(report, fees, ct);
        var refund = Math.Max(paid - request.FinalLateReturnFee, 0m);
        if (refund > 0m)
        {
            var transferred = await wallet.TransferBetweenUsersAsync(booking, refund, booking.OwnerId, booking.CustomerId,
                WalletTransactionType.Refund, $"checkout_fee_refund_{dispute.Id}_{report.Version}",
                $"Hoàn chênh lệch phụ phí checkout theo tranh chấp #{dispute.Id}", DateTime.UtcNow, ct);
            if (transferred != refund)
                throw new ValidationException(["Ví chủ xe chưa đủ hoàn chênh lệch phụ phí. Cần bổ sung tiền trước khi hoàn tất quyết định; chưa ghi nhận đã hoàn."]);
        }
        if (request.ActualReturnAt.HasValue) report.ActualReturnAt = ValidateReturnAt(booking, request.ActualReturnAt.Value);
        report.ReportPdfUrl = null; report.CustomerSignatureUrl = null;
        var reason = $"Điều chỉnh theo quyết định tranh chấp #{dispute.Id}: {dispute.Resolution}";
        await ReplaceFeesAsync(booking, fees, request.FinalLateReturnFee, Math.Min(paid, request.FinalLateReturnFee), reason, ct);
        report.Version++;
        booking.UpdatedAt = DateTime.UtcNow; repo.Update(booking);
        await repo.AddInspectionRevisionAsync(Snapshot(report, request.FinalLateReturnFee, dispute.DecidedBy ?? dispute.ClosedBy ?? dispute.OpenedBy, reason), ct);
    }

    private static void EnsureVersion(InspectionReport report, int expected)
    {
        if (expected != report.Version) throw new ValidationException(["Biên bản đã thay đổi. Vui lòng tải lại và kiểm tra phiên bản mới."]);
    }

    private async Task EnsureOriginalSnapshotAsync(InspectionReport report, List<BookingSurcharge> fees, CancellationToken ct)
    {
        if ((await repo.GetInspectionRevisionsAsync(report.Id, ct)).Count == 0)
            await repo.AddInspectionRevisionAsync(Snapshot(report, fees.Where(f => f.FeeType == "LateReturn" && f.Status != "Cancelled").Sum(f => f.Amount), report.StaffId, "Bản gốc trước điều chỉnh"), ct);
    }

    private async Task ReplaceFeesAsync(Booking booking, List<BookingSurcharge> fees, decimal finalFee, decimal alreadyPaid, string reason, CancellationToken ct)
    {
        foreach (var fee in fees.Where(f => f.FeeType == "LateReturn" && f.Status != "Cancelled"))
        {
            fee.Status = "Cancelled"; fee.UpdatedAt = DateTime.UtcNow;
            fee.EvidenceNote = $"{fee.EvidenceNote} | Được thay thế: {reason}";
        }
        if (finalFee == 0m) return;
        var term = (await repo.GetSurchargeTermsAsync(booking.Id, ct)).FirstOrDefault(t => t.FeeType == "LateReturn")
            ?? throw new ValidationException(["Booking thiếu điều khoản phụ phí trả trễ; cần đối soát trước khi điều chỉnh."]);
        foreach (var (amount, status) in new[] { (alreadyPaid, "Charged"), (finalFee - alreadyPaid, booking.Status == "Returning" ? "PendingConfirmation" : "Unpaid") })
        {
            if (amount <= 0m) continue;
            await repo.AddSurchargeAsync(new BookingSurcharge
            {
                BookingId = booking.Id, BookingSurchargeTermId = term.Id, FeeType = "LateReturn", Name = term.Name,
                Amount = amount, UnitPrice = amount, Quantity = 1m, CalculationMethod = "Adjustment",
                Status = status, EvidenceNote = reason, Description = reason,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            }, ct);
        }
    }
}
