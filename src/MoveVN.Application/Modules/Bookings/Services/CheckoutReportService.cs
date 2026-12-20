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
    public static bool IsAdditionalFee(string type) => type is "Cleaning" or "Deodorization" or "Custom";
    public static bool IsCheckoutFee(string type) => type is "LateReturn" or "ExcessMileage" || IsAdditionalFee(type);

    public static bool BlocksOwnerReceipt(BookingSurcharge fee)
        => IsCheckoutFee(fee.FeeType) && fee.Amount > 0
            && fee.Status is "PendingConfirmation" or "Unpaid" or "ExternalPending";

    public async Task<List<BookingSurcharge>> PrepareAdditionalAsync(Booking booking, IReadOnlyCollection<CheckoutSurchargeSelection> selections, long actor, CancellationToken ct)
    {
        if (selections.Count > 50 || selections.Select(s => s.TermId).Distinct().Count() != selections.Count)
            throw new ValidationException(["Danh sách phụ thu không hợp lệ hoặc trùng lặp."]);
        var terms = await repo.GetSurchargeTermsAsync(booking.Id, ct);
        var result = new List<BookingSurcharge>();
        foreach (var selection in selections)
        {
            var term = terms.FirstOrDefault(t => t.Id == selection.TermId && IsAdditionalFee(t.FeeType))
                ?? throw new ValidationException(["Chỉ chọn phụ thu đã được lưu trong điều khoản của booking này."]);
            if (selection.Quantity <= 0 || selection.Quantity > 1000000 || decimal.Round(selection.Quantity, 2) != selection.Quantity
                || term.CalculationMethod == "Fixed" && selection.Quantity != decimal.Truncate(selection.Quantity)
                || term.CalculationMethod is not ("Fixed" or "PerKm" or "PerHour" or "PerDay") || term.UnitPrice <= 0
                || string.IsNullOrWhiteSpace(selection.Note) || selection.Note.Length > 1000)
                throw new ValidationException(["Phụ thu cần số lượng hợp lệ và lý do phát sinh (tối đa 1000 ký tự). Phí cố định cần số lượng nguyên."]);
            var amount = selection.Quantity * term.UnitPrice;
            if (term.MaxAmount.HasValue) amount = Math.Min(amount, Math.Max(term.MaxAmount.Value, 0));
            result.Add(new BookingSurcharge {
                BookingId = booking.Id, BookingSurchargeTermId = term.Id, FeeType = term.FeeType, Name = term.Name,
                Description = term.Description, CalculationMethod = term.CalculationMethod, UnitPrice = term.UnitPrice,
                Quantity = selection.Quantity, Amount = Math.Round(amount, 0, MidpointRounding.AwayFromZero), MaxAmount = term.MaxAmount,
                Status = "PendingConfirmation", CreatedBy = actor, EvidenceNote = selection.Note.Trim()
            });
        }
        return result;
    }

    public async Task ReplaceAdditionalAsync(Booking booking, List<BookingSurcharge> prepared, CancellationToken ct)
    {
        var existing = (await repo.GetSurchargesAsync(booking.Id, ct)).Where(f => IsAdditionalFee(f.FeeType) && f.Status != "Cancelled").ToList();
        if (existing.Any(f => f.Status != "PendingConfirmation"))
            throw new ValidationException(["Phụ thu đã xác nhận cần điều chỉnh qua tranh chấp."]);
        foreach (var fee in existing) { fee.Status = "Cancelled"; fee.UpdatedAt = DateTime.UtcNow; }
        foreach (var fee in prepared) await repo.AddSurchargeAsync(fee, ct);
    }

    public static BookingSurchargeTerm LateReturnTerm(Booking booking, VehicleSurchargePolicy policy) => new()
    {
        BookingId = booking.Id, VehicleId = booking.VehicleId, VehicleSurchargePolicyId = policy.Id,
        FeeType = "LateReturn", Name = policy.Name, Description = policy.Description,
        CalculationMethod = policy.CalculationMethod, UnitPrice = policy.UnitPrice,
        LateGraceHours = policy.LateGraceHours, LateDayThresholdHours = policy.LateDayThresholdHours,
        LateDailyRate = policy.LateDailyRate, MaxAmount = policy.MaxAmount, CreatedAt = DateTime.UtcNow
    };

    public async Task RecalculateMileageAsync(Booking booking, InspectionReport report, long actor, CancellationToken ct)
    {
        var checkIn = await repo.GetInspectionReportAsync(booking.Id, "CheckIn", ct);
        var term = (await repo.GetSurchargeTermsAsync(booking.Id, ct)).FirstOrDefault(t => t.FeeType == "ExcessMileage");
        var result = ExcessMileageSurchargeCalculator.Calculate(booking, checkIn?.OdometerKm, report.OdometerKm, term);
        var fees = (await repo.GetSurchargesAsync(booking.Id, ct)).Where(f => f.FeeType == "ExcessMileage" && f.Status != "Cancelled").ToList();
        if (fees.Any(f => f.Status is "Charged" or "Unpaid"))
            throw new ValidationException(["Phí vượt km đã xác nhận cần được đối soát trước khi sửa."]);
        foreach (var fee in fees) { fee.Status = "Cancelled"; fee.UpdatedAt = DateTime.UtcNow; }
        if (result is null || result.Amount <= 0) return;
        await repo.AddSurchargeAsync(new BookingSurcharge
        {
            BookingId = booking.Id, BookingSurchargeTermId = term!.Id, FeeType = "ExcessMileage", Name = term.Name,
            CalculationMethod = "PerKm", UnitPrice = term.UnitPrice, Quantity = result.ExcessKm, Amount = result.Amount,
            MaxAmount = term.MaxAmount, Status = "PendingConfirmation", CreatedBy = actor,
            Description = $"Đã đi {result.TravelledKm} km; hạn mức {result.IncludedKm} km; vượt {result.ExcessKm} km.",
            EvidenceNote = $"Km nhận: {checkIn!.OdometerKm}; km trả: {report.OdometerKm}. Chờ khách xác nhận.",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        }, ct);
    }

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
        var term = (await repo.GetSurchargeTermsAsync(bookingId, ct)).FirstOrDefault(t => t.FeeType.Equals("LateReturn", StringComparison.OrdinalIgnoreCase));
        if (request.FinalLateReturnFee > 0m && term is null)
            throw new ValidationException(["Booking thiếu điều khoản phụ phí trả trễ; cần đối soát trước khi ra quyết định."]);
        if (term?.MaxAmount is decimal maximum && request.FinalLateReturnFee > maximum)
            throw new ValidationException(["Phụ phí cuối cùng vượt mức tối đa đã thỏa thuận."]);
        await PrepareDecisionFeesAsync(booking, request, ct);
        if (request.ActualReturnAt.HasValue) await ValidateReturnAtAsync(booking, request.ActualReturnAt.Value, ct);
    }
    public static void ValidateDetails(int? km, bool damage, string? description, InspectionReport? checkIn)
    {
        if (km < 0) throw new ValidationException(["Số kilomet không được âm."]);
        if (checkIn?.OdometerKm is int initial && (!km.HasValue || km < initial))
            throw new ValidationException(["Cần nhập kilomet trả xe, không thấp hơn kilomet lúc nhận xe."]);
        if (damage && string.IsNullOrWhiteSpace(description))
            throw new ValidationException(["Cần mô tả hư hỏng khi biên bản có ghi nhận hư hỏng."]);
    }

    public static async Task<DateTime?> ConfirmedPickupAtAsync(IBookingRepository repository, Booking booking, CancellationToken ct)
    {
        var history = await repository.GetStatusHistoryAsync(booking.Id, ct);
        return history.Where(h => h.ToStatus == "InProgress")
            .Select(h => (DateTime?)h.CreatedAt)
            .Min();
    }

    public static async Task<DateTime> RentalStartUtcAsync(IBookingRepository repository, Booking booking, CancellationToken ct)
        => await ConfirmedPickupAtAsync(repository, booking, ct) ?? booking.StartDate;

    public static DateTime TruncateToMinute(DateTime value)
        => value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMinute));

    public static async Task<DateTime> CheckoutStartAsync(IBookingRepository repository, Booking booking, CancellationToken ct)
    {
        // Use confirmed pickup time once InProgress; fallback to scheduled start before handover.
        var start = await RentalStartUtcAsync(repository, booking, ct);
        // Inputs capture minutes; accept the minute of confirmed handover.
        return TruncateToMinute(start);
    }

    public static async Task<DateTime> NormalizeReturnAtAsync(IBookingRepository repository, Booking booking, DateTime value, DateTime? nowUtc, CancellationToken ct)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var at = RentalAvailabilityRules.InputToUtc(value);
        var rentalStart = await RentalStartUtcAsync(repository, booking, ct);
        var minAllowed = TruncateToMinute(rentalStart);
        if (at < minAllowed || at > now)
            throw new ValidationException(["Giờ bàn giao phải nằm từ lúc bắt đầu thuê đến hiện tại."]);
        // Minute-precision input in the current minute keeps server seconds so handover times stay natural.
        if (at.Second == 0 && at.Millisecond == 0 && TruncateToMinute(at) == TruncateToMinute(now) && now >= rentalStart)
            at = now;
        else if (at < rentalStart)
            at = rentalStart <= now ? rentalStart : now;
        return at;
    }

    public static DateTime? ResolveReturnAt(DateTime? actualReturnAt, DateTime? pickupConfirmedAt, DateTime? checkOutCreatedAt)
    {
        if (!actualReturnAt.HasValue || !pickupConfirmedAt.HasValue) return actualReturnAt;
        if (actualReturnAt.Value >= pickupConfirmedAt.Value) return actualReturnAt;
        // Legacy fast-checkout records could save minute-truncated ActualReturnAt earlier than PickupConfirmedAt;
        // recover the real submission timestamp (CheckOut.CreatedAt) when submitted shortly after pickup.
        if (checkOutCreatedAt.HasValue
            && checkOutCreatedAt.Value >= pickupConfirmedAt.Value
            && (checkOutCreatedAt.Value - pickupConfirmedAt.Value) <= TimeSpan.FromMinutes(10))
            return checkOutCreatedAt.Value;
        return pickupConfirmedAt.Value;
    }

    private Task<DateTime> ValidateReturnAtAsync(Booking booking, DateTime value, CancellationToken ct)
        => NormalizeReturnAtAsync(repo, booking, value, DateTime.UtcNow, ct);

    public static InspectionReportRevision Snapshot(InspectionReport report, decimal fee, long actor, string reason, decimal mileageFee = 0m, IEnumerable<BookingSurcharge>? additional = null) => new()
    {
        InspectionReportId = report.Id, Version = report.Version, ChangedBy = actor, Reason = reason.Trim(),
        SnapshotJson = JsonSerializer.Serialize(new { report.ActualReturnAt, report.OdometerKm, report.FuelLevel,
            report.DamageNoted, report.DamageDescription, report.ReportPdfUrl, report.CustomerSignatureUrl,
            LateReturnFee = fee, ExcessMileageFee = mileageFee, AdditionalSurcharges = additional?.Where(f => IsAdditionalFee(f.FeeType) && f.Status != "Cancelled").GroupBy(f => f.BookingSurchargeTermId).Select(g => new {
                TermId = g.Key, Name = g.First().Name,
                Quantity = g.All(f => f.CalculationMethod == "Adjustment") ? 1 : g.Sum(f => f.Quantity),
                UnitPrice = g.All(f => f.CalculationMethod == "Adjustment") ? g.Sum(f => f.Amount) : g.First().UnitPrice,
                Amount = g.Sum(f => f.Amount), Note = string.Join(" | ", g.Select(f => f.EvidenceNote).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct())
            }).ToList() }), CreatedAt = DateTime.UtcNow
    };

    public async Task<InspectionReport> AmendAsync(Booking booking, long actor, AmendCheckoutRequest request, CancellationToken ct)
    {
        if (booking.OwnerId != actor) throw new ValidationException(["Chỉ chủ xe được sửa biên bản này."]);
        if (booking.Status != "Returning" && booking.Status != "InProgress") throw new ValidationException(["Chỉ sửa biên bản trước khi khách xác nhận. Biên bản đã xác nhận cần xử lý qua tranh chấp."]);
        if (string.IsNullOrWhiteSpace(request.Reason)) throw new ValidationException(["Cần nhập lý do sửa biên bản."]);
        var report = await repo.GetInspectionReportAsync(booking.Id, "CheckOut", ct)
            ?? throw new NotFoundException("Chưa có biên bản trả xe.");
        EnsureVersion(report, request.ExpectedVersion);
        var checkIn = await repo.GetInspectionReportAsync(booking.Id, "CheckIn", ct);
        ValidateDetails(request.OdometerKm, request.DamageNoted, request.DamageDescription, checkIn);
        var at = await ValidateReturnAtAsync(booking, request.ActualReturnAt, ct);
        var additional = request.AdditionalSurcharges is null ? null : await PrepareAdditionalAsync(booking, request.AdditionalSurcharges, actor, ct);
        var fees = await repo.GetSurchargesAsync(booking.Id, ct);
        if (fees.Any(f => f.FeeType == "LateReturn" && f.Status is "Charged" or "Unpaid"))
            throw new ValidationException(["Phụ phí đã xác nhận hoặc đã thu cần điều chỉnh qua tranh chấp."]);
        await EnsureOriginalSnapshotAsync(report, fees, ct);
        if (booking.Status == "InProgress" && !report.RequiresRevision)
            throw new ValidationException(["Chưa có yêu cầu lập lại biên bản trả xe."]);
        booking.Status = "Returning";
        report.ActualReturnAt = at; report.OdometerKm = request.OdometerKm;
        report.FuelLevel = request.FuelLevel?.Trim(); report.DamageNoted = request.DamageNoted;
        report.DamageDescription = request.DamageNoted ? request.DamageDescription!.Trim() : null;
        report.ReportPdfUrl = null; report.CustomerSignatureUrl = null;
        report.RequiresRevision = false; report.RevisionReason = null;
        var term = (await repo.GetSurchargeTermsAsync(booking.Id, ct)).FirstOrDefault(t => t.FeeType.Equals("LateReturn", StringComparison.OrdinalIgnoreCase));
        if (request.ApplyCurrentLateReturnPolicy)
        {
            if (term is not null) throw new ValidationException(["Đơn đã có điều khoản trả trễ; không được thay bằng chính sách mới."]);
            var policy = (await repo.GetActiveSurchargePoliciesAsync(booking.VehicleId, ct))
                .FirstOrDefault(p => p.FeeType.Equals("LateReturn", StringComparison.OrdinalIgnoreCase))
                ?? throw new ValidationException(["Xe chưa có chính sách trả trễ đang áp dụng."]);
            term = LateReturnTerm(booking, policy);
            await repo.AddSurchargeTermsAsync([term], ct);
            await repo.SaveChangesAsync(ct);
            request.Reason = $"{request.Reason.Trim()} | Đề xuất bổ sung điều khoản trả trễ hiện tại; chờ khách đồng ý.";
        }
        var result = term is null ? null : LateReturnSurchargeCalculator.Calculate(booking, at, term);
        var finalFee = Math.Round(result?.Amount ?? 0m, 0);
        await ReplaceFeesAsync(booking, fees, finalFee, 0m, request.Reason, ct);
        await RecalculateMileageAsync(booking, report, actor, ct);
        if (additional is not null) await ReplaceAdditionalAsync(booking, additional, ct);
        await repo.SaveChangesAsync(ct);
        report.Version++;
        booking.UpdatedAt = DateTime.UtcNow; repo.Update(booking);
        await repo.AddInspectionRevisionAsync(Snapshot(report, finalFee, actor, request.Reason, (await repo.GetSurchargesAsync(booking.Id, ct)).Where(f => f.FeeType == "ExcessMileage" && f.Status != "Cancelled").Sum(f => f.Amount), await repo.GetSurchargesAsync(booking.Id, ct)), ct);
        return report;
    }

    private sealed record DecisionFee(string Type, long TermId, decimal Amount, List<BookingSurcharge> Existing, BookingSurchargeTerm? Term);

    private async Task<List<DecisionFee>> PrepareDecisionFeesAsync(Booking booking, CheckoutAdjustmentRequest request, CancellationToken ct)
    {
        var fees = (await repo.GetSurchargesAsync(booking.Id, ct)).Where(f => f.Status != "Cancelled").ToList();
        var terms = await repo.GetSurchargeTermsAsync(booking.Id, ct);
        var targets = new List<DecisionFee>();
        void Add(string type, long termId, decimal amount)
        {
            if (amount < 0 || amount != decimal.Truncate(amount) || amount > 1_000_000_000_000m)
                throw new ValidationException(["Phụ phí cuối cùng phải là số nguyên VND không âm, tối đa 1.000 tỷ đồng."]);
            var term = terms.FirstOrDefault(t => t.Id == termId && t.FeeType == type);
            if (amount > 0 && term is null)
                throw new ValidationException(["Khoản phí điều chỉnh phải thuộc điều khoản đã lưu trong booking."]);
            if (term?.MaxAmount is decimal maximum && amount > maximum)
                throw new ValidationException(["Phụ phí cuối cùng vượt mức tối đa đã thỏa thuận."]);
            var existing = fees.Where(f => f.FeeType == type && (type is "LateReturn" or "ExcessMileage" || f.BookingSurchargeTermId == termId)).ToList();
            if (existing.Any(f => f.Status is not ("PendingConfirmation" or "Unpaid" or "ExternalPending" or "Charged" or "PaidExternal")))
                throw new ValidationException(["Khoản phí có trạng thái chưa thể đối soát."]);
            var paidExternal = existing.Where(f => f.Status == "PaidExternal").Sum(f => f.Amount);
            var walletPaid = existing.Where(f => f.Status == "Charged").Sum(f => f.Amount);
            if (paidExternal > 0 && paidExternal + walletPaid > amount && !request.RefundExternalPaymentsToWallet)
                throw new ValidationException(["Khoản đã trả trực tiếp cần xác nhận hoàn chênh lệch từ ví chủ xe vào ví khách trước khi ra quyết định."]);
            targets.Add(new(type, termId, amount, existing, term));
        }
        var late = terms.FirstOrDefault(t => t.FeeType == "LateReturn");
        Add("LateReturn", late?.Id ?? 0, request.FinalLateReturnFee);
        if (request.FinalExcessMileageFee.HasValue)
        {
            var mileage = terms.FirstOrDefault(t => t.FeeType == "ExcessMileage");
            Add("ExcessMileage", mileage?.Id ?? 0, request.FinalExcessMileageFee.Value);
        }
        var additional = request.AdditionalSurchargeAdjustments ?? [];
        if (additional.Count > 50 || additional.Select(a => a.TermId).Distinct().Count() != additional.Count)
            throw new ValidationException(["Danh sách điều chỉnh phụ thu bị trùng hoặc quá 50 khoản."]);
        foreach (var adjustment in additional)
        {
            var term = terms.FirstOrDefault(t => t.Id == adjustment.TermId && IsAdditionalFee(t.FeeType))
                ?? throw new ValidationException(["Phụ thu điều chỉnh không thuộc booking."]);
            if (!fees.Any(f => f.BookingSurchargeTermId == term.Id && IsAdditionalFee(f.FeeType)))
                throw new ValidationException(["Chỉ điều chỉnh phụ thu đã có trong biên bản."]);
            Add(term.FeeType, term.Id, adjustment.FinalAmount);
        }
        return targets;
    }

    public async Task ApplyDecisionAsync(Booking booking, Dispute dispute, CheckoutAdjustmentRequest request, CancellationToken ct)
    {
        // Recheck all constraints when the decision takes effect, including after both parties accept.
        await ValidateAdjustmentAsync(booking.Id, request, ct);
        var report = (await repo.GetInspectionReportAsync(booking.Id, "CheckOut", ct))!;
        var targets = await PrepareDecisionFeesAsync(booking, request, ct);
        var fees = await repo.GetSurchargesAsync(booking.Id, ct);
        var refund = targets.Sum(target => Math.Max(target.Existing.Where(f => f.Status is "Charged" or "PaidExternal").Sum(f => f.Amount) - target.Amount, 0));
        if (refund > 0)
        {
            var transferred = await wallet.TransferBetweenUsersAsync(booking, refund, booking.OwnerId, booking.CustomerId,
                WalletTransactionType.Refund, $"checkout_fee_refund_{dispute.Id}_{report.Version}",
                $"Hoàn chênh lệch phụ phí theo tranh chấp #{dispute.Id}", DateTime.UtcNow, ct);
            if (transferred != refund)
                throw new ValidationException(["Ví chủ xe chưa đủ hoàn chênh lệch phụ phí. Cần bổ sung tiền trước khi hoàn tất quyết định; chưa ghi nhận đã hoàn."]);
        }
        await EnsureOriginalSnapshotAsync(report, fees, ct);
        var reason = $"Điều chỉnh theo quyết định tranh chấp #{dispute.Id}: {dispute.Resolution}";
        foreach (var target in targets)
        {
            var walletPaid = target.Existing.Where(f => f.Status == "Charged").Sum(f => f.Amount);
            var externalPaid = target.Existing.Where(f => f.Status == "PaidExternal").Sum(f => f.Amount);
            // Refund direct payments first; keep wallet-paid history for the remaining fee.
            var retainedWallet = Math.Min(walletPaid, target.Amount);
            var retainedExternal = Math.Min(externalPaid, target.Amount - retainedWallet);
            var unpaid = target.Amount - retainedWallet - retainedExternal;
            var pendingExternal = target.Existing.Any(f => f.Status == "ExternalPending");
            foreach (var old in target.Existing)
            {
                old.Status = "Cancelled"; old.UpdatedAt = DateTime.UtcNow;
                old.EvidenceNote = $"{old.EvidenceNote} | Được thay thế: {reason}";
            }
            foreach (var (amount, status) in new[] {
                (retainedWallet, "Charged"), (retainedExternal, "PaidExternal"),
                (unpaid, booking.Status == "Returning" ? "PendingConfirmation" : pendingExternal ? "ExternalPending" : "Unpaid")
            })
            {
                if (amount <= 0) continue;
                var fee = new BookingSurcharge {
                    BookingId = booking.Id, BookingSurchargeTermId = target.TermId, FeeType = target.Type,
                    Name = target.Term?.Name ?? target.Existing.FirstOrDefault()?.Name ?? target.Type,
                    Amount = amount, UnitPrice = amount, Quantity = 1, CalculationMethod = "Adjustment",
                    Status = status, EvidenceNote = reason, Description = reason, CreatedBy = dispute.DecidedBy,
                    CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
                };
                await repo.AddSurchargeAsync(fee, ct);
                fees.Add(fee);
            }
        }
        if (request.ActualReturnAt.HasValue) report.ActualReturnAt = await ValidateReturnAtAsync(booking, request.ActualReturnAt.Value, ct);
        report.ReportPdfUrl = null; report.CustomerSignatureUrl = null;
        report.RequiresRevision = false; report.RevisionReason = null;
        report.Version++;
        booking.UpdatedAt = DateTime.UtcNow; repo.Update(booking);
        await repo.AddInspectionRevisionAsync(Snapshot(report,
            fees.Where(f => f.FeeType == "LateReturn" && f.Status != "Cancelled").Sum(f => f.Amount),
            dispute.DecidedBy ?? dispute.ClosedBy ?? dispute.OpenedBy, reason,
            fees.Where(f => f.FeeType == "ExcessMileage" && f.Status != "Cancelled").Sum(f => f.Amount), fees), ct);
    }

    private static void EnsureVersion(InspectionReport report, int expected)
    {
        if (expected != report.Version) throw new ValidationException(["Biên bản đã thay đổi. Vui lòng tải lại và kiểm tra phiên bản mới."]);
    }

    private async Task EnsureOriginalSnapshotAsync(InspectionReport report, List<BookingSurcharge> fees, CancellationToken ct)
    {
        if ((await repo.GetInspectionRevisionsAsync(report.Id, ct)).Count == 0)
            await repo.AddInspectionRevisionAsync(Snapshot(report, fees.Where(f => f.FeeType == "LateReturn" && f.Status != "Cancelled").Sum(f => f.Amount), report.StaffId, "Bản gốc trước điều chỉnh", fees.Where(f => f.FeeType == "ExcessMileage" && f.Status != "Cancelled").Sum(f => f.Amount), fees), ct);
    }

    private async Task ReplaceFeesAsync(Booking booking, List<BookingSurcharge> fees, decimal finalFee, decimal alreadyPaid, string reason, CancellationToken ct)
    {
        foreach (var fee in fees.Where(f => f.FeeType == "LateReturn" && f.Status != "Cancelled"))
        {
            fee.Status = "Cancelled"; fee.UpdatedAt = DateTime.UtcNow;
            fee.EvidenceNote = $"{fee.EvidenceNote} | Được thay thế: {reason}";
        }
        if (finalFee == 0m) return;
        var term = (await repo.GetSurchargeTermsAsync(booking.Id, ct)).FirstOrDefault(t => t.FeeType.Equals("LateReturn", StringComparison.OrdinalIgnoreCase))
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
