using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;

namespace MoveVN.Api.Controllers;

[ApiController]
[Route("api/promotions")]
[Authorize]
public class PromotionsController : ControllerBase
{
    private readonly IPromotionService _svc;
    private readonly ISponsorObligationService _sponsorObligationService;
    private readonly IFeeReceivableService _feeReceivableService;
    private readonly ICurrentUserContext _currentUser;

    public PromotionsController(
        IPromotionService svc,
        ISponsorObligationService sponsorObligationService,
        IFeeReceivableService feeReceivableService,
        ICurrentUserContext currentUser)
    {
        _svc = svc;
        _sponsorObligationService = sponsorObligationService;
        _feeReceivableService = feeReceivableService;
        _currentUser = currentUser;
    }

    private long GetUserId() => _currentUser.UserId ?? 0;

    private PromotionActor GetActor()
        // Admin wins when an account has both roles: an admin action must never be
        // attributed to (and restricted by) that person's own owner account.
        => User.IsInRole("Admin")
            ? PromotionActor.Admin(GetUserId())
            : PromotionActor.Owner(GetUserId());

    [HttpPost]
    [Authorize(Roles = "Admin,Owner")]
    public async Task<ActionResult<ApiResponse<PromotionResponse>>> Create([FromBody] CreatePromotionRequest req, CancellationToken ct)
    {
        // Owner identity comes from the token, never from req.OwnerId.
        var result = await _svc.CreateAsync(req, GetActor(), ct);
        return Ok(ApiResponse<PromotionResponse>.Succeeded(result));
    }

    [HttpPut("{id:long}")]
    [Authorize(Roles = "Admin,Owner")]
    public async Task<ActionResult<ApiResponse<PromotionResponse>>> Update(long id, [FromBody] UpdatePromotionRequest req, CancellationToken ct)
    {
        var result = await _svc.UpdateAsync(id, req, GetActor(), ct);
        return Ok(ApiResponse<PromotionResponse>.Succeeded(result));
    }

    [HttpDelete("{id:long}")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<object>>> Delete(long id, CancellationToken ct)
    {
        await _svc.DeleteAsync(id, ct);
        return Ok(ApiResponse<object>.Succeeded(new { message = "Đã xóa." }));
    }

    [HttpPatch("{id:long}/toggle")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<object>>> ToggleActive(long id, CancellationToken ct)
    {
        var isActive = await _svc.ToggleActiveAsync(id, ct);
        return Ok(ApiResponse<object>.Succeeded(new { isActive }));
    }

    [HttpGet("{id:long}")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<PromotionResponse>>> GetById(long id, CancellationToken ct)
    {
        var result = await _svc.GetByIdAsync(id, ct);
        if (result is null) return NotFound(ApiResponse<PromotionResponse>.Failed("NOT_FOUND", "Không tìm thấy."));
        return Ok(ApiResponse<PromotionResponse>.Succeeded(result));
    }

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<object>>> List([FromQuery] string? keyword, [FromQuery] bool? isActive,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var (items, total) = await _svc.GetListAsync(keyword, isActive, page, pageSize, ct);
        return Ok(ApiResponse<object>.Succeeded(new { items, total, page, pageSize }));
    }

    [HttpPost("validate")]
    [Authorize(Roles = "Admin,Customer")]
    public async Task<ActionResult<ApiResponse<ApplyPromotionResponse>>> Validate([FromBody] ApplyPromotionRequest req, CancellationToken ct)
    {
        var userId = GetUserId();
        var result = await _svc.ValidateAndCalculateAsync(req, userId, ct);
        if (!result.Success)
            return Ok(ApiResponse<ApplyPromotionResponse>.Failed("PROMO_INVALID", result.Message!));
        return Ok(ApiResponse<ApplyPromotionResponse>.Succeeded(result));
    }

    [HttpGet("{id:long}/usages")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<List<PromotionUsageResponse>>>> GetUsages(long id, CancellationToken ct)
    {
        var result = await _svc.GetUsagesAsync(id, ct);
        return Ok(ApiResponse<List<PromotionUsageResponse>>.Succeeded(result));
    }

    [HttpGet("active")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<List<PromotionResponse>>>> GetActive([FromQuery] long? vehicleId, CancellationToken ct)
    {
        var result = await _svc.GetActiveForCustomerAsync(vehicleId, ct);
        return Ok(ApiResponse<List<PromotionResponse>>.Succeeded(result));
    }

    [HttpPost("{id:long}/approve")]
    [Authorize(Roles = "Owner")]
    public async Task<ActionResult<ApiResponse<PromotionResponse>>> Approve(long id, CancellationToken ct)
    {
        var ownerId = GetUserId();
        var result = await _svc.ApproveAsync(id, ownerId, ct);
        return Ok(ApiResponse<PromotionResponse>.Succeeded(result));
    }

    [HttpPost("{id:long}/admin-approve")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<PromotionResponse>>> AdminApprove(long id, CancellationToken ct)
    {
        var result = await _svc.AdminUpdateApprovalAsync(id, "Approved", GetUserId(), ct);
        return Ok(ApiResponse<PromotionResponse>.Succeeded(result));
    }

    [HttpPost("{id:long}/admin-reject")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<PromotionResponse>>> AdminReject(long id, CancellationToken ct)
    {
        var result = await _svc.AdminUpdateApprovalAsync(id, "Rejected", GetUserId(), ct);
        return Ok(ApiResponse<PromotionResponse>.Succeeded(result));
    }

    [HttpPost("{id:long}/reject")]
    [Authorize(Roles = "Owner")]
    public async Task<ActionResult<ApiResponse<PromotionResponse>>> Reject(long id, CancellationToken ct)
    {
        var ownerId = GetUserId();
        var result = await _svc.RejectAsync(id, ownerId, ct);
        return Ok(ApiResponse<PromotionResponse>.Succeeded(result));
    }

    [HttpGet("pending")]
    [Authorize(Roles = "Owner")]
    public async Task<ActionResult<ApiResponse<List<PromotionResponse>>>> GetPending(CancellationToken ct)
    {
        var ownerId = GetUserId();
        var result = await _svc.GetPendingForOwnerAsync(ownerId, ct);
        return Ok(ApiResponse<List<PromotionResponse>>.Succeeded(result));
    }

    [HttpGet("my")]
    [Authorize(Roles = "Owner")]
    public async Task<ActionResult<ApiResponse<List<PromotionResponse>>>> GetMy(CancellationToken ct)
    {
        var ownerId = GetUserId();
        var result = await _svc.GetMyPromotionsAsync(ownerId, ct);
        return Ok(ApiResponse<List<PromotionResponse>>.Succeeded(result));
    }

    // Owner picker for the Admin promotion form (replaces raw numeric owner IDs).
    [HttpGet("owners")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<List<PromotionOwnerOptionResponse>>>> GetOwnerOptions(CancellationToken ct)
    {
        var result = await _svc.GetOwnerOptionsAsync(ct);
        return Ok(ApiResponse<List<PromotionOwnerOptionResponse>>.Succeeded(result));
    }

    // Admin-published global campaigns this owner is invited to join.
    [HttpGet("invitations")]
    [Authorize(Roles = "Owner")]
    public async Task<ActionResult<ApiResponse<List<PromotionResponse>>>> GetInvitations(CancellationToken ct)
    {
        var result = await _svc.GetInvitationsForOwnerAsync(GetUserId(), ct);
        return Ok(ApiResponse<List<PromotionResponse>>.Succeeded(result));
    }

    // Owner opt-in/opt-out. The owner is always the authenticated user.
    [HttpPost("{id:long}/participation")]
    [Authorize(Roles = "Owner")]
    public async Task<ActionResult<ApiResponse<PromotionResponse>>> SetParticipation(
        long id, [FromBody] SetPromotionParticipationRequest req, CancellationToken ct)
    {
        var result = await _svc.SetParticipationAsync(id, GetUserId(), req.Accept, ct);
        return Ok(ApiResponse<PromotionResponse>.Succeeded(result));
    }

    [HttpGet("{id:long}/participation")]
    [Authorize(Roles = "Owner")]
    public async Task<ActionResult<ApiResponse<PromotionParticipationResponse?>>> GetParticipation(long id, CancellationToken ct)
    {
        var result = await _svc.GetParticipationAsync(id, GetUserId(), ct);
        return Ok(ApiResponse<PromotionParticipationResponse?>.Succeeded(result));
    }

    // Read-only sponsor reconciliation for one booking (Admin only).
    // Returns the four pillars separated on purpose: voucher attribution,
    // recorded obligations, verified collection, and sponsor-paid. Sponsor-paid
    // stays null/NotTracked until an approved disbursement ledger exists, so an
    // obligation is never surfaced as paid/earmarked cash.
    [HttpGet("bookings/{bookingId:long}/sponsor-statement")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<BookingSponsorStatement>>> GetSponsorStatement(long bookingId, CancellationToken ct)
    {
        var statement = await _sponsorObligationService.GetBookingStatementAsync(bookingId, ct);
        return Ok(ApiResponse<BookingSponsorStatement>.Succeeded(statement));
    }

    // Promotion-level attribution rollup (Admin only, read-only).
    [HttpGet("{id:long}/sponsor-attribution")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<SponsorAttributionSummary>>> GetSponsorAttribution(long id, CancellationToken ct)
    {
        var summary = await _svc.GetSponsorAttributionSummaryAsync(id, ct);
        return Ok(ApiResponse<SponsorAttributionSummary>.Succeeded(summary));
    }

    // Sponsor budget + feature-flag snapshot (Admin only, read-only).
    [HttpGet("sponsor-budget")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<SponsorBudgetSnapshot>>> GetSponsorBudget(CancellationToken ct)
    {
        var snapshot = await _sponsorObligationService.GetBudgetSnapshotAsync(ct);
        return Ok(ApiResponse<SponsorBudgetSnapshot>.Succeeded(snapshot));
    }

    // Platform-fee shortfall owed by the owner for one booking (Admin only).
    [HttpGet("bookings/{bookingId:long}/fee-receivable")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<FeeReceivableResponse>>> GetFeeReceivable(long bookingId, CancellationToken ct)
    {
        var receivable = await _feeReceivableService.GetByBookingAsync(bookingId, ct);
        if (receivable is null)
            return Ok(ApiResponse<FeeReceivableResponse>.Succeeded(null!));

        var payments = await _feeReceivableService.GetPaymentsAsync(bookingId, ct);
        return Ok(ApiResponse<FeeReceivableResponse>.Succeeded(new FeeReceivableResponse
        {
            Id = receivable.Id,
            BookingId = receivable.BookingId,
            OwnerId = receivable.OwnerId,
            AmountDue = receivable.AmountDue,
            AmountCollected = receivable.AmountCollected,
            AmountOutstanding = receivable.AmountOutstanding,
            Status = receivable.Status,
            Payments = payments.Select(p => new FeeReceivablePaymentResponse
            {
                Id = p.Id,
                Amount = p.Amount,
                Method = p.Method,
                ReferenceId = p.ReferenceId,
                Note = p.Note,
                CreatedAt = p.CreatedAt,
            }).ToList(),
        }));
    }

    // Record a verified collection of the platform-fee shortfall (Admin only).
    [HttpPost("bookings/{bookingId:long}/fee-receivable/collect")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<object>>> CollectFeeReceivable(
        long bookingId, [FromBody] CollectFeeReceivableRequest req, CancellationToken ct)
    {
        var result = await _feeReceivableService.RecordCollectionAsync(bookingId, new FeeReceivableCollectionRequest(
            req.Amount, req.Method, req.ReferenceId, req.IdempotencyKey, req.Note), ct);
        return Ok(ApiResponse<object>.Succeeded(new
        {
            applied = result.Applied,
            reason = result.Reason,
            outstanding = result.Receivable?.AmountOutstanding,
            status = result.Receivable?.Status,
        }));
    }

    // Waive the platform-fee shortfall (Admin only; reason + audit required).
    [HttpPost("bookings/{bookingId:long}/fee-receivable/waive")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<object>>> WaiveFeeReceivable(
        long bookingId, [FromBody] WaiveFeeReceivableRequest req, CancellationToken ct)
    {
        var result = await _feeReceivableService.WaiveAsync(bookingId, req.Amount, req.Reason, GetUserId(), ct);
        return Ok(ApiResponse<object>.Succeeded(new
        {
            applied = result.Applied,
            reason = result.Reason,
            outstanding = result.Receivable?.AmountOutstanding,
            status = result.Receivable?.Status,
        }));
    }
}
