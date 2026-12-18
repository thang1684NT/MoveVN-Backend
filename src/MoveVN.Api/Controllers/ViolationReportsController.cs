using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.ViolationReports;

namespace MoveVN.Api.Controllers;

[Authorize]
[Route("api/violation-reports")]
public sealed class ViolationReportsController(IViolationReportService service, ICurrentUserContext user) : BaseApiController
{
    private long Actor => user.UserId ?? throw new ViolationException(401, "Vui lòng đăng nhập.");
    private bool Staff => User.IsInRole("Admin") || User.IsInRole("Staff");
    [HttpGet("reasons")]
    public IActionResult Reasons() => Ok(ApiResponse<ViolationOption[]>.Succeeded(ViolationRules.Reasons));
    [HttpGet("my")]
    public Task<IActionResult> Mine([FromQuery] ViolationQuery q, CancellationToken ct) => Handle(() => service.ListAsync(Actor, false, q, ct));
    [Authorize(Roles = "Admin,Staff")]
    [HttpGet("queue")]
    public Task<IActionResult> Queue([FromQuery] ViolationQuery q, CancellationToken ct) => Handle(() => service.ListAsync(Actor, true, q, ct));
    [HttpGet("{id:guid}")]
    public Task<IActionResult> Detail(Guid id, CancellationToken ct) => Handle(() => service.GetAsync(id, Actor, Staff, ct));
    [Authorize(Roles = "Customer,Owner")]
    [HttpPost]
    public Task<IActionResult> Create(CreateViolationRequest req, CancellationToken ct) => Handle(() => service.CreateAsync(Actor, req, ct), 201);
    [Authorize(Roles = "Customer,Owner")]
    [HttpPost("chat-message")]
    public Task<IActionResult> CreateChat(CreateChatViolationRequest req, CancellationToken ct) => Handle(() => service.CreateChatAsync(Actor, req, ct), 201);
    [Authorize(Roles = "Owner")]
    [HttpGet("vehicles/{vehicleId:long}/restriction")]
    public Task<IActionResult> Restriction(long vehicleId, CancellationToken ct) => Handle(() => service.GetVehicleRestrictionAsync(Actor, vehicleId, ct));
    [Authorize(Roles = "Owner")]
    [HttpPost("vehicles/{vehicleId:long}/appeal")]
    public Task<IActionResult> Appeal(long vehicleId, SubmitVehicleAppealRequest req, CancellationToken ct)
        => Handle(() => service.SubmitVehicleAppealAsync(Actor, vehicleId, req, ct));
    [Authorize(Roles = "Admin,Staff")]
    [HttpGet("{id:guid}/chat-evidence/{index:int}")]
    public async Task<IActionResult> ChatEvidence(Guid id, int index, CancellationToken ct)
    {
        try
        {
            var image = await service.GetChatEvidenceImageAsync(id, Actor, index, ct);
            Response.Headers.CacheControl = "no-store";
            return File(image.Bytes, image.ContentType);
        }
        catch (ViolationException ex)
        {
            return StatusCode(ex.Status, ApiResponse<object>.Failed("VIOLATION_ERROR", ex.Message));
        }
    }
    [Authorize(Roles = "Admin,Staff")]
    [HttpPost("{id:guid}/actions")]
    public Task<IActionResult> Change(Guid id, ChangeViolationRequest req, CancellationToken ct) => Handle(() => service.ChangeAsync(id, Actor, req, ct));

    [Authorize(Roles = "Customer,Owner")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [HttpPost("evidence")]
    public async Task<IActionResult> Evidence(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length is <= 0 or > 5 * 1024 * 1024)
            return BadRequest(ApiResponse<object>.Failed("VIOLATION_ERROR", "Ảnh phải có dung lượng từ 1 byte đến 5 MB."));
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!new[] { ".jpg", ".jpeg", ".png", ".webp" }.Contains(ext))
            return BadRequest(ApiResponse<object>.Failed("VIOLATION_ERROR", "Chỉ chấp nhận ảnh JPG, PNG hoặc WebP."));
        await using var stream = file.OpenReadStream();
        var header = new byte[12]; var read = await stream.ReadAtLeastAsync(header, 12, throwOnEndOfStream: false, cancellationToken: ct);
        var png = read >= 8 && header.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var jpg = read >= 3 && header[0] == 255 && header[1] == 216 && header[2] == 255;
        var webp = read >= 12 && System.Text.Encoding.ASCII.GetString(header, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(header, 8, 4) == "WEBP";
        if (!(ext == ".png" && png || ext is ".jpg" or ".jpeg" && jpg || ext == ".webp" && webp))
            return BadRequest(ApiResponse<object>.Failed("VIOLATION_ERROR", "Nội dung ảnh không khớp định dạng."));
        // Buffer the small validated file: provider streams are not required to support seeking.
        using var buffer = new MemoryStream();
        await buffer.WriteAsync(header.AsMemory(0, read), ct); await stream.CopyToAsync(buffer, ct); buffer.Position = 0;
        return await Handle(async () => new { url = await service.UploadAsync(Actor, buffer, Guid.NewGuid().ToString("N") + ext, ct) });
    }
    private async Task<IActionResult> Handle<T>(Func<Task<T>> action, int status = 200)
    {
        try { return StatusCode(status, ApiResponse<T>.Succeeded(await action())); }
        catch (ViolationException ex) { return StatusCode(ex.Status, ApiResponse<object>.Failed("VIOLATION_ERROR", ex.Message)); }
    }
}
