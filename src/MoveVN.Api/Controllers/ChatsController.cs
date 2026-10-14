using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Chats.DTOs;
using MoveVN.Application.Modules.Chats.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize]
[Route("api/chats")]
public class ChatsController : BaseApiController
{
    private readonly IChatService _chatService;
    private readonly ICurrentUserContext _currentUserContext;

    public ChatsController(IChatService chatService, ICurrentUserContext currentUserContext)
    {
        _chatService = chatService;
        _currentUserContext = currentUserContext;
    }

    [HttpGet("rooms")]
    public async Task<ActionResult<ApiResponse<PagedResult<ChatRoomResponse>>>> GetRooms(
        [FromQuery] ChatRoomListRequest request,
        CancellationToken cancellationToken = default)
        => Success(await _chatService.GetRoomsAsync(GetUserId(), request, cancellationToken));

    [HttpPost("rooms/booking/{bookingId:long}")]
    public async Task<ActionResult<ApiResponse<ChatRoomResponse>>> GetOrCreateRoomByBooking(
        long bookingId,
        CancellationToken cancellationToken = default)
        => Success(await _chatService.GetOrCreateRoomByBookingAsync(bookingId, GetUserId(), cancellationToken));

    [HttpGet("rooms/{roomId}")]
    public async Task<ActionResult<ApiResponse<ChatRoomResponse>>> GetRoom(
        string roomId,
        CancellationToken cancellationToken = default)
        => Success(await _chatService.GetRoomByIdAsync(roomId, GetUserId(), cancellationToken));

    [HttpGet("rooms/{roomId}/messages")]
    public async Task<ActionResult<ApiResponse<PagedResult<ChatMessageResponse>>>> GetMessages(
        string roomId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
        => Success(await _chatService.GetMessagesAsync(roomId, GetUserId(), page, pageSize, cancellationToken));

    [HttpPost("rooms/{roomId}/messages")]
    public async Task<ActionResult<ApiResponse<ChatMessageResponse>>> SendMessage(
        string roomId,
        SendChatMessageRequest request,
        CancellationToken cancellationToken = default)
        => Success(await _chatService.SendMessageAsync(roomId, GetUserId(), request, cancellationToken));

    [HttpPut("rooms/{roomId}/read")]
    public async Task<ActionResult<ApiResponse<ChatRoomResponse>>> MarkRoomAsRead(
        string roomId,
        CancellationToken cancellationToken = default)
        => Success(await _chatService.MarkRoomAsReadAsync(roomId, GetUserId(), cancellationToken));

    [HttpGet("rooms/{roomId}/messages/search")]
    public async Task<ActionResult<ApiResponse<PagedResult<ChatMessageResponse>>>> Search(string roomId, [FromQuery] string keyword, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => Success(await _chatService.SearchMessagesAsync(roomId, GetUserId(), keyword, page, pageSize, ct));

    [HttpGet("rooms/{roomId}/images")]
    public async Task<ActionResult<ApiResponse<PagedResult<ChatMessageResponse>>>> Images(string roomId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => Success(await _chatService.GetImagesAsync(roomId, GetUserId(), page, pageSize, ct));

    [HttpGet("rooms/{roomId}/messages/{messageId}")]
    public async Task<ActionResult<ApiResponse<ChatMessageResponse>>> Message(string roomId, string messageId, CancellationToken ct = default)
        => Success(await _chatService.GetMessageAsync(roomId, GetUserId(), messageId, ct));

    [HttpPost("rooms/{roomId}/messages/images")]
    [RequestSizeLimit(21 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 21 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<ChatMessageResponse>>> SendImages(string roomId, [FromForm] ChatImageForm form, CancellationToken ct = default)
    {
        if (form.Files.Count is < 1 or > 4 || form.Files.Any(file => file.Length is 0 or > 5 * 1024 * 1024))
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Chọn từ 1 đến 4 ảnh, mỗi ảnh tối đa 5 MB."]);
        if (!await _chatService.CanAccessRoomAsync(roomId, GetUserId(), ct)) throw new AppException(ErrorCode.FORBIDDEN);
        var images = new List<ChatImageUpload>();
        foreach (var file in form.Files)
        {
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            images.Add(new(buffer.ToArray(), file.FileName, file.ContentType));
        }
        return Success(await _chatService.SendImagesAsync(roomId, GetUserId(), new SendChatMessageRequest { Content = form.Content ?? "", ReplyToId = form.ReplyToId, ClientMessageId = form.ClientMessageId }, images, ct));
    }

    [HttpGet("rooms/{roomId}/messages/{messageId}/attachments/{index:int}")]
    public async Task<IActionResult> Image(string roomId, string messageId, int index, CancellationToken ct = default)
    {
        var file = await _chatService.GetImageAsync(roomId, GetUserId(), messageId, index, ct);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(file.Bytes, file.ContentType);
    }

    private long GetUserId()
        => _currentUserContext.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED);
}

public class ChatImageForm
{
    public string? Content { get; set; }
    public string? ReplyToId { get; set; }
    public string? ClientMessageId { get; set; }
    public List<IFormFile> Files { get; set; } = [];
}
