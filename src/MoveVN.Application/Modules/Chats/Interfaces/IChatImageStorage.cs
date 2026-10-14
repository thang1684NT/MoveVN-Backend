using MoveVN.Application.Modules.Chats.DTOs;

namespace MoveVN.Application.Modules.Chats.Interfaces;

public interface IChatImageStorage
{
    Task<ChatImageStored> UploadAsync(ChatImageUpload image, string roomId, CancellationToken ct);
    Task<byte[]> DownloadAsync(string publicId, CancellationToken ct);
    Task DeleteAsync(string publicId, CancellationToken ct);
}
