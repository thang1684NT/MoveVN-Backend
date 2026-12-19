using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Infrastructure.Persistence.Repositories.Disputes;

public class DisputeRepository : IDisputeRepository
{
    private readonly AppDbContext _context;

    public DisputeRepository(AppDbContext context)
    {
        _context = context;
    }

    public Task<Booking?> GetBookingByIdAsync(long bookingId, CancellationToken cancellationToken = default)
        => _context.Bookings.FirstOrDefaultAsync(booking => booking.Id == bookingId, cancellationToken);

    public Task<bool> HasPlatformPaymentAsync(long bookingId, string scope, CancellationToken cancellationToken = default)
        => _context.WalletTransactions.AsNoTracking().AnyAsync(transaction =>
            transaction.ReferenceId == bookingId && transaction.Status == "Completed"
            && transaction.Type == (scope == "BookingDeposit" ? WalletTransactionType.BookingPayment : WalletTransactionType.PlatformFeeRevenue), cancellationToken);

    public Task<Dispute?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
        => _context.Disputes.FirstOrDefaultAsync(dispute => dispute.Id == id, cancellationToken);

    public Task<Report?> GetReportByIdAsync(long id, CancellationToken cancellationToken = default)
        => _context.Reports.FirstOrDefaultAsync(report => report.Id == id, cancellationToken);

    public Task<InspectionReport?> GetInspectionReportAsync(long bookingId, string type, CancellationToken cancellationToken = default)
        => _context.InspectionReports.FirstOrDefaultAsync(report => report.BookingId == bookingId && report.Type == type, cancellationToken);

    public Task<bool> HasOpenDisputeForBookingAsync(long bookingId, CancellationToken cancellationToken = default)
        => OpenDisputes(bookingId).AnyAsync(cancellationToken);

    public Task<Dispute?> GetOpenDisputeForBookingAsync(long bookingId, CancellationToken cancellationToken = default)
        => OpenDisputes(bookingId).AsNoTracking().OrderByDescending(d => d.Id).FirstOrDefaultAsync(cancellationToken);

    private IQueryable<Dispute> OpenDisputes(long bookingId)
        => _context.Disputes.Where(dispute =>
            dispute.BookingId == bookingId
            && !dispute.IsTrafficFine
            && !_context.Reports.Any(r => r.Id == dispute.ReportId && r.ReportType == "TrafficFine")
            && dispute.Status != "Resolved");

    public Task<decimal> GetCompletedPlatformSettlementForBookingAsync(long bookingId, CancellationToken cancellationToken = default)
        => _context.Disputes
            .Where(dispute => dispute.BookingId == bookingId && dispute.PlatformSettlementCompletedAt != null)
            .SumAsync(dispute => dispute.PlatformSettledAmount, cancellationToken);

    public Task<decimal> GetCompletedDepositRefundForBookingAsync(long bookingId, CancellationToken cancellationToken = default)
        => _context.WalletTransactions
            .Where(transaction =>
                transaction.Type == WalletTransactionType.Refund
                && transaction.Status == "Completed"
                && (transaction.IdempotencyKey == $"booking_deposit_refund_{bookingId}"
                    || (transaction.IdempotencyKey.StartsWith("dispute_deposit_refund_")
                        && _context.Disputes.Any(dispute =>
                            dispute.Id == transaction.ReferenceId
                            && dispute.BookingId == bookingId))))
            .SumAsync(transaction => transaction.Amount, cancellationToken);

    public async Task AddDisputeAsync(Dispute dispute, CancellationToken cancellationToken = default)
        => await _context.Disputes.AddAsync(dispute, cancellationToken);

    public async Task AddReportAsync(Report report, CancellationToken cancellationToken = default)
        => await _context.Reports.AddAsync(report, cancellationToken);

    public async Task AddAuditLogAsync(AuditLog auditLog, CancellationToken cancellationToken = default)
        => await _context.AuditLogs.AddAsync(auditLog, cancellationToken);

    public Task<bool> HasAdminReceivedAsync(long disputeId, long adminId, CancellationToken cancellationToken = default)
        => _context.AuditLogs.AsNoTracking().AnyAsync(log => log.EntityType == "Dispute" && log.EntityId == disputeId
            && log.ActorId == adminId && log.ActorRole == "Admin" && log.Action == "DisputeInvestigating", cancellationToken);

    public async Task AddEvidenceSubmissionAsync(DisputeEvidenceSubmission submission, CancellationToken cancellationToken = default)
        => await _context.DisputeEvidenceSubmissions.AddAsync(submission, cancellationToken);

    public void Update(Dispute dispute)
        => _context.Disputes.Update(dispute);

    public void UpdateReport(Report report)
        => _context.Reports.Update(report);

    public async Task<(List<DisputeListItem> Items, int TotalCount)> GetUserDisputesAsync(long userId, DisputeListRequest request, CancellationToken cancellationToken = default)
    {
        var query = ApplyFilters(BuildListQuery().Where(dispute => dispute.CustomerId == userId || dispute.OwnerId == userId), request);
        var totalCount = await query.CountAsync(cancellationToken);
        var items = await ApplyPaging(query, request).ToListAsync(cancellationToken);
        return (items, totalCount);
    }

    public async Task<(List<DisputeListItem> Items, int TotalCount)> GetStaffQueueAsync(DisputeListRequest request, CancellationToken cancellationToken = default)
    {
        var query = ApplyFilters(BuildListQuery(), request);
        var totalCount = await query.CountAsync(cancellationToken);
        var items = await ApplyPaging(query, request).ToListAsync(cancellationToken);
        return (items, totalCount);
    }

    public async Task<DisputeDetailResponse?> GetDetailByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        var item = await BuildListQuery().FirstOrDefaultAsync(dispute => dispute.Id == id, cancellationToken);
        if (item is null)
        {
            return null;
        }

        var booking = (await GetBookingByIdAsync(item.BookingId, cancellationToken))!;
        var terms = await _context.BookingSurchargeTerms.AsNoTracking().Where(t => t.BookingId == item.BookingId).ToListAsync(cancellationToken);
        var inspectionReports = await GetInspectionReportsAsync(item.BookingId, cancellationToken);
        var images = await GetCheckInOutImagesAsync(item.BookingId, cancellationToken);
        var fees = await _context.BookingSurcharges.AsNoTracking()
            .Where(f => f.BookingId == item.BookingId && f.Status != "Cancelled")
            .ToListAsync(cancellationToken);
        var mappedReports = new List<MoveVN.Application.Modules.Bookings.DTOs.InspectionReportResponse>();
        foreach (var report in inspectionReports)
        {
            var mapped = MapInspectionReport(report, images);
            mapped.IsCustomerConfirmed = report.Type == "CheckIn" ? booking.Status is "InProgress" or "Returning" or "Returned" or "Completed" : booking.Status is "Returned" or "Completed";
            mapped.RequiresRevision = report.RequiresRevision;
            mapped.RevisionReason = report.RevisionReason;
            if (report.Type == "CheckOut")
            {
                mapped.LateReturnFee = fees.Where(f => f.FeeType == "LateReturn").Sum(f => f.Amount);
                mapped.ExcessMileageFee = fees.Where(f => f.FeeType == "ExcessMileage").Sum(f => f.Amount);
                mapped.PendingSurchargeAmount = fees.Where(f => f.Status == "PendingConfirmation").Sum(f => f.Amount);
                mapped.PaidSurchargeAmount = fees.Where(f => f.Status is "Charged" or "PaidExternal").Sum(f => f.Amount);
                mapped.OutstandingSurchargeAmount = fees.Where(f => f.Status is "Unpaid" or "ExternalPending").Sum(f => f.Amount);
                mapped.ExternalPendingSurchargeAmount = fees.Where(f => f.Status == "ExternalPending").Sum(f => f.Amount);
                mapped.ExternalPaidSurchargeAmount = fees.Where(f => f.Status == "PaidExternal").Sum(f => f.Amount);
                mapped.AdditionalSurcharges = fees.Where(f => CheckoutReportService.IsAdditionalFee(f.FeeType))
                    .GroupBy(f => f.BookingSurchargeTermId).Select(g => new CheckoutSurchargeResponse {
                        TermId = g.Key, Name = g.First().Name, Amount = g.Sum(f => f.Amount),
                        Quantity = g.All(f => f.CalculationMethod == "Adjustment") ? 1 : g.Sum(f => f.Quantity), UnitPrice = g.All(f => f.CalculationMethod == "Adjustment") ? g.Sum(f => f.Amount) : g.First().UnitPrice,
                        Note = string.Join(" | ", g.Select(f => f.EvidenceNote).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct())
                    }).ToList();
                var initial = inspectionReports.FirstOrDefault(r => r.Type == "CheckIn");
                mapped.InitialOdometerKm = initial?.OdometerKm;
                var mileage = terms.FirstOrDefault(t => t.FeeType == "ExcessMileage");
                if (mileage is not null && initial?.OdometerKm is int initialKm && report.OdometerKm is int finalKm && finalKm >= initialKm)
                {
                    // Display stored charges even when a legacy allowance is incomplete.
                    mapped.TravelledKm = finalKm - initialKm;
                    if (mileage.IncludedKm is >= 0 && mileage.AllowanceScope is "PerDay" or "PerBooking")
                    {
                        mapped.IncludedKm = mileage.IncludedKm.Value * (mileage.AllowanceScope == "PerDay" ? Math.Max(booking.TotalDays, 1) : 1);
                        mapped.ExcessKm = Math.Max(mapped.TravelledKm.Value - mapped.IncludedKm.Value, 0);
                    }
                }
                var late = terms.FirstOrDefault(t => t.FeeType == "LateReturn");
                mapped.LateReturnHours = report.ActualReturnAt.HasValue ? Math.Round(Math.Max((decimal)(report.ActualReturnAt.Value - booking.EndDate).TotalHours, 0), 2) : 0;
                mapped.LateReturnFeeStatus = late is null && mapped.LateReturnHours > 0 ? "MissingPolicy" : mapped.LateReturnHours > 0 ? "Configured" : "OnTime";
                mapped.Revisions = await _context.Set<InspectionReportRevision>().AsNoTracking()
                    .Where(r => r.InspectionReportId == report.Id).OrderBy(r => r.Version).ToListAsync(cancellationToken);
                mapped.DisplayVersion = Math.Max(1, mapped.Revisions.Count);
            }
            else if (report.Type == "CheckIn")
            {
                var checkInRevisionCount = await _context.Set<InspectionReportRevision>().AsNoTracking()
                    .CountAsync(r => r.InspectionReportId == report.Id, cancellationToken);
                mapped.DisplayVersion = checkInRevisionCount + 1;
            }
            mappedReports.Add(mapped);
        }

        var fine = await _context.Set<TrafficFineCase>().AsNoTracking().Include(f => f.PaymentProofs)
            .SingleOrDefaultAsync(f => f.DisputeId == id, cancellationToken);
        var detail = new DisputeDetailResponse
        {
            TrafficFine = fine is null ? null : MoveVN.Application.Modules.Disputes.Services.TrafficFineService.Map(fine),
            TrafficFineStatus = item.TrafficFineStatus,
            TrafficFineAmount = item.TrafficFineAmount,
            TrafficFineDueAt = item.TrafficFineDueAt,
            CheckoutAdjustmentJson = await _context.Disputes.Where(d => d.Id == id).Select(d => d.CheckoutAdjustmentJson).FirstOrDefaultAsync(cancellationToken),
            CheckoutAdjustmentAppliedAt = await _context.Disputes.Where(d => d.Id == id).Select(d => d.CheckoutAdjustmentAppliedAt).FirstOrDefaultAsync(cancellationToken),
            PaymentScope = item.PaymentScope,
            PaymentAdjustmentNote = item.PaymentAdjustmentNote,
            AdminManaged = item.AdminManaged,
            CustomerAccepted = item.CustomerAccepted,
            OwnerAccepted = item.OwnerAccepted,
            CustomerAcceptedAt = item.CustomerAcceptedAt,
            OwnerAcceptedAt = item.OwnerAcceptedAt,
            Id = item.Id,
            BookingId = item.BookingId,
            BookingCode = item.BookingCode,
            VehicleName = item.VehicleName,
            VehicleLicensePlate = item.VehicleLicensePlate,
            OpenedBy = item.OpenedBy,
            OpenedByName = item.OpenedByName,
            CustomerId = item.CustomerId,
            CustomerName = item.CustomerName,
            OwnerId = item.OwnerId,
            OwnerName = item.OwnerName,
            AssignedStaffId = item.AssignedStaffId,
            AssignedStaffName = item.AssignedStaffName,
            Status = item.Status,
            ReportType = item.ReportType,
            Description = item.Description,
            EvidenceUrls = item.EvidenceUrls,
            Resolution = item.Resolution,
            ContactAuthoritiesIfUnresolved = item.ContactAuthoritiesIfUnresolved,
            CompensationDirection = item.CompensationDirection,
            SettlementMethod = item.SettlementMethod,
            CompensationAmount = item.CompensationAmount,
            CompensationTotalAmount = item.CompensationTotalAmount,
            CustomerResponsibilityPercent = item.CustomerResponsibilityPercent,
            OwnerResponsibilityPercent = item.OwnerResponsibilityPercent,
            AdminApprovedAmount = item.AdminApprovedAmount,
            FinalCompensationAmount = item.FinalCompensationAmount,
            PlatformSettledAmount = item.PlatformSettledAmount,
            PlatformSettlementCompletedAt = item.PlatformSettlementCompletedAt,
            ExternalSettlementAmount = item.ExternalSettlementAmount,
            CustomerExternalConfirmed = item.CustomerExternalConfirmed,
            CustomerExternalConfirmedAt = item.CustomerExternalConfirmedAt,
            OwnerExternalConfirmed = item.OwnerExternalConfirmed,
            OwnerExternalConfirmedAt = item.OwnerExternalConfirmedAt,
            DecidedBy = item.DecidedBy,
            DecisionIssuedAt = item.DecisionIssuedAt,
            ClosedBy = item.ClosedBy,
            ClosedAt = item.ClosedAt,
            AdminCloseReason = item.AdminCloseReason,
            EscalatedBy = item.EscalatedBy,
            EscalatedAt = item.EscalatedAt,
            EvidenceRequestedFrom = item.EvidenceRequestedFrom,
            EvidenceRequestMessage = item.EvidenceRequestMessage,
            EvidenceRequestedAt = item.EvidenceRequestedAt,
            EvidenceRespondedAt = item.EvidenceRespondedAt,
            ResolvedAt = item.ResolvedAt,
            CreatedAt = item.CreatedAt,
            UpdatedAt = item.UpdatedAt,
            AuditLogs = await GetAuditLogsAsync(id, cancellationToken),
            EvidenceSubmissions = await GetEvidenceSubmissionsAsync(id, cancellationToken),
            InspectionReports = mappedReports
        };
        if (MoveVN.Application.Modules.Disputes.Services.DisputeOwnerPayment.IsPayable(detail))
        {
            var ownerBank = await _context.OwnerProfiles.AsNoTracking()
                .SingleOrDefaultAsync(profile => profile.UserId == item.OwnerId, cancellationToken);
            detail.OwnerPayment = MoveVN.Application.Modules.Disputes.Services.DisputeOwnerPayment.Create(detail, ownerBank);
        }
        return detail;
    }

    public async Task<List<InspectionReport>> GetInspectionReportsAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.InspectionReports
            .AsNoTracking()
            .Where(report => report.BookingId == bookingId)
            .OrderByDescending(report => report.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<List<CheckInOutImage>> GetCheckInOutImagesAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.CheckInOutImages
            .AsNoTracking()
            .Where(image => image.BookingId == bookingId)
            .OrderBy(image => image.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<List<DisputeEvidenceSubmissionItem>> GetEvidenceSubmissionsAsync(long disputeId, CancellationToken cancellationToken = default)
        => await (from submission in _context.DisputeEvidenceSubmissions.AsNoTracking()
                  join user in _context.Users.AsNoTracking() on submission.SubmittedBy equals user.Id
                  where submission.DisputeId == disputeId
                  orderby submission.CreatedAt
                  select new DisputeEvidenceSubmissionItem
                  {
                      Id = submission.Id,
                      SubmittedBy = submission.SubmittedBy,
                      SubmittedByName = user.FullName,
                      SubmittedRole = submission.SubmittedRole,
                      Message = submission.Message,
                      EvidenceUrls = submission.EvidenceUrls,
                      CreatedAt = submission.CreatedAt
                  }).ToListAsync(cancellationToken);

    public async Task<List<long>> GetStaffUserIdsAsync(CancellationToken cancellationToken = default)
        => await GetUserIdsByRolesAsync([UserRoleType.Staff.ToString()], cancellationToken);

    public async Task<List<long>> GetAdminUserIdsAsync(CancellationToken cancellationToken = default)
        => await GetUserIdsByRolesAsync([UserRoleType.Admin.ToString()], cancellationToken);

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try { await _context.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException)
        {
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Dispute was updated by another user. Reload and retry."]);
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: "23505", ConstraintName: "IX_Disputes_booking_id" })
        {
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Booking already has an active dispute."]);
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: "23505", ConstraintName: "UX_TrafficFineCases_NoticeKey" })
        {
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Thông báo phạt nguội này đã có hồ sơ. Vui lòng kiểm tra hồ sơ hiện có."]);
        }
    }

    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken = default)
    {
        if (_context.Database.CurrentTransaction != null)
        {
            await action(cancellationToken);
            return;
        }
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await action(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            _context.ChangeTracker.Clear();
            throw;
        }
    }

    private IQueryable<DisputeListItem> BuildListQuery()
        => from dispute in _context.Disputes.AsNoTracking()
           join booking in _context.Bookings.AsNoTracking()
               on dispute.BookingId equals booking.Id
           join vehicleRow in _context.Vehicles.AsNoTracking()
               on booking.VehicleId equals vehicleRow.Id into vehicleJoin
           from vehicle in vehicleJoin.DefaultIfEmpty()
           join opener in _context.Users.AsNoTracking()
               on dispute.OpenedBy equals opener.Id
           join customer in _context.Users.AsNoTracking()
               on booking.CustomerId equals customer.Id
           join owner in _context.Users.AsNoTracking()
               on booking.OwnerId equals owner.Id
           join staffUser in _context.Users.AsNoTracking()
               on dispute.AssignedStaffId equals staffUser.Id into staffJoin
           from staff in staffJoin.DefaultIfEmpty()
           join reportRow in _context.Reports.AsNoTracking()
               on dispute.ReportId equals reportRow.Id into reportJoin
           from report in reportJoin.DefaultIfEmpty()
           join fineRow in _context.Set<TrafficFineCase>().AsNoTracking()
               on dispute.Id equals fineRow.DisputeId into fineJoin
           from fine in fineJoin.DefaultIfEmpty()
           select new DisputeListItem
           {
               TrafficFineStatus = fine == null ? null : fine.Status,
               TrafficFineAmount = fine == null ? null : fine.Amount,
               TrafficFineDueAt = fine == null ? null : fine.DueAt,
               PaymentScope = dispute.PaymentScope,
               PaymentAdjustmentNote = dispute.PaymentAdjustmentNote,
               AdminManaged = dispute.AdminManaged || dispute.EscalatedAt != null,
               CustomerAccepted = dispute.CustomerAccepted,
               OwnerAccepted = dispute.OwnerAccepted,
               CustomerAcceptedAt = dispute.CustomerAcceptedAt,
               OwnerAcceptedAt = dispute.OwnerAcceptedAt,
               Id = dispute.Id,
               BookingId = dispute.BookingId,
               BookingCode = booking.BookingCode,
               VehicleName = vehicle == null
                   ? null
                   : ((vehicle.Brand == null ? "" : vehicle.Brand.Name) + " " + (vehicle.Model == null ? "" : vehicle.Model.Name) + " " + vehicle.Year).Trim(),
               VehicleLicensePlate = vehicle == null ? null : vehicle.LicensePlate,
               OpenedBy = dispute.OpenedBy,
               OpenedByName = opener.FullName,
               CustomerId = booking.CustomerId,
               CustomerName = customer.FullName,
               OwnerId = booking.OwnerId,
               OwnerName = owner.FullName,
               AssignedStaffId = dispute.AssignedStaffId,
               AssignedStaffName = staff == null ? null : staff.FullName,
               Status = dispute.Status,
               ReportType = report == null ? "Dispute" : report.ReportType,
               Description = report == null ? string.Empty : report.Description,
               EvidenceUrls = report == null ? null : report.EvidenceUrls,
                Resolution = dispute.Resolution,
                ContactAuthoritiesIfUnresolved = dispute.ContactAuthoritiesIfUnresolved,
               CompensationDirection = dispute.CompensationDirection,
               SettlementMethod = dispute.SettlementMethod,
                CompensationAmount = dispute.CompensationAmount,
                CompensationTotalAmount = dispute.CompensationTotalAmount,
                CustomerResponsibilityPercent = dispute.CustomerResponsibilityPercent,
                OwnerResponsibilityPercent = dispute.OwnerResponsibilityPercent,
               AdminApprovedAmount = dispute.AdminApprovedAmount,
               FinalCompensationAmount = dispute.AdminApprovedAmount ?? dispute.CompensationAmount,
               PlatformSettledAmount = dispute.PlatformSettledAmount,
               PlatformSettlementCompletedAt = dispute.PlatformSettlementCompletedAt,
               ExternalSettlementAmount = dispute.ExternalSettlementAmount,
               CustomerExternalConfirmed = dispute.CustomerExternalConfirmed,
               CustomerExternalConfirmedAt = dispute.CustomerExternalConfirmedAt,
               OwnerExternalConfirmed = dispute.OwnerExternalConfirmed,
               OwnerExternalConfirmedAt = dispute.OwnerExternalConfirmedAt,
               DecidedBy = dispute.DecidedBy,
               DecisionIssuedAt = dispute.DecisionIssuedAt,
               ClosedBy = dispute.ClosedBy,
               ClosedAt = dispute.ClosedAt,
               AdminCloseReason = dispute.AdminCloseReason,
               EscalatedBy = dispute.EscalatedBy,
               EscalatedAt = dispute.EscalatedAt,
               EvidenceRequestedFrom = dispute.EvidenceRequestedFrom,
               EvidenceRequestMessage = dispute.EvidenceRequestMessage,
               EvidenceRequestedAt = dispute.EvidenceRequestedAt,
               EvidenceRespondedAt = dispute.EvidenceRespondedAt,
               ResolvedAt = dispute.ResolvedAt,
               CreatedAt = dispute.CreatedAt,
               UpdatedAt = dispute.UpdatedAt
           };

    private static IQueryable<DisputeListItem> ApplyFilters(IQueryable<DisputeListItem> query, DisputeListRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.ReportType))
            query = query.Where(d => d.ReportType == request.ReportType.Trim());
        if (!string.IsNullOrWhiteSpace(request.TrafficFineStatus))
            query = query.Where(d => d.TrafficFineStatus == request.TrafficFineStatus.Trim());
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var status = request.Status.Trim().ToLowerInvariant();
            query = query.Where(dispute => dispute.Status.ToLower() == status);
        }

        if (!string.IsNullOrWhiteSpace(request.Keyword))
        {
            var keyword = request.Keyword.Trim().ToLowerInvariant();
            query = query.Where(dispute =>
                dispute.BookingCode.ToLower().Contains(keyword)
                || (dispute.VehicleName != null && dispute.VehicleName.ToLower().Contains(keyword))
                || (dispute.VehicleLicensePlate != null && dispute.VehicleLicensePlate.ToLower().Contains(keyword))
                || dispute.CustomerName.ToLower().Contains(keyword)
                || dispute.OwnerName.ToLower().Contains(keyword)
                || dispute.Description.ToLower().Contains(keyword));
        }

        return query;
    }

    private static IQueryable<DisputeListItem> ApplyPaging(IQueryable<DisputeListItem> query, DisputeListRequest request)
        => query
            .OrderByDescending(dispute => dispute.CreatedAt)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize);

    private async Task<List<DisputeAuditLogItem>> GetAuditLogsAsync(long disputeId, CancellationToken cancellationToken)
        => await (from log in _context.AuditLogs.AsNoTracking()
                  join actor in _context.Users.AsNoTracking()
                      on log.ActorId equals actor.Id into actorJoin
                  from actor in actorJoin.DefaultIfEmpty()
                  where log.EntityType == "Dispute" && log.EntityId == disputeId
                  orderby log.CreatedAt
                  select new DisputeAuditLogItem
                  {
                      Id = log.Id,
                      ActorId = log.ActorId,
                      ActorRole = log.ActorRole,
                      ActorName = actor == null ? "System" : actor.FullName,
                      Action = log.Action,
                      OldValue = log.OldValue,
                      NewValue = log.NewValue,
                      CreatedAt = log.CreatedAt
                  })
            .ToListAsync(cancellationToken);

    private async Task<List<long>> GetUserIdsByRolesAsync(string[] roleNames, CancellationToken cancellationToken)
        => await _context.UserRoles
            .AsNoTracking()
            .Join(_context.Roles.AsNoTracking(),
                userRole => userRole.RoleId,
                role => role.Id,
                (userRole, role) => new { userRole.UserId, role.Name })
            .Where(row => roleNames.Contains(row.Name))
            .Where(row => _context.Users.Any(user => user.Id == row.UserId && user.Status == "Active"))
            .Select(row => row.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

    private static MoveVN.Application.Modules.Bookings.DTOs.InspectionReportResponse MapInspectionReport(
        InspectionReport report,
        IReadOnlyCollection<CheckInOutImage> images)
        => new()
        {
            Id = report.Id,
            BookingId = report.BookingId,
            Type = report.Type,
            CreatedByUserId = report.StaffId,
            Version = report.Version,
            ActualReturnAt = report.ActualReturnAt,
            OdometerKm = report.OdometerKm,
            FuelLevel = report.FuelLevel,
            DamageNoted = report.DamageNoted,
            DamageDescription = report.DamageDescription,
            ReportPdfUrl = report.ReportPdfUrl,
            CustomerSignatureUrl = report.CustomerSignatureUrl,
            IsCustomerConfirmed = false,
            CreatedAt = report.CreatedAt,
            Images = images
                .Where(image => image.InspectionId == report.Id && (report.Type != "CheckIn" || report.Version == 1 || image.CreatedAt >= report.CreatedAt))
                .Select(image => new MoveVN.Application.Modules.Bookings.DTOs.CheckInOutImageResponse
                {
                    Id = image.Id,
                    BookingId = image.BookingId,
                    InspectionId = image.InspectionId,
                    ImageUrl = image.ImageUrl,
                    ImageType = image.ImageType,
                    PhotoCategory = image.PhotoCategory,
                    UploadedBy = image.UploadedBy,
                    CreatedAt = image.CreatedAt,
                })
                .ToList()
        };
}
