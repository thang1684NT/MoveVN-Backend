using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Chats.DTOs;
using MoveVN.Application.Modules.Chats.Interfaces;

namespace MoveVN.Infrastructure.Services;

public sealed class ChatImageStorage(IConfiguration config, IHttpClientFactory http) : IChatImageStorage
{
    private Cloudinary Client()
    {
        var cloud = config["CLOUDINARY_CLOUD_NAME"];
        var key = config["CLOUDINARY_API_KEY"];
        var secret = config["CLOUDINARY_API_SECRET"];
        if (string.IsNullOrWhiteSpace(cloud) || string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(secret))
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Chưa cấu hình kho ảnh chat. Vui lòng liên hệ quản trị viên."]);
        return new Cloudinary(new Account(cloud, key, secret));
    }

    public async Task<ChatImageStored> UploadAsync(ChatImageUpload image, string roomId, CancellationToken ct)
    {
        using var stream = new MemoryStream(image.Bytes, writable: false);
        var result = await Client().UploadAsync(new ImageUploadParams
        {
            File = new FileDescription(image.Name, stream), Folder = $"movevn/chat/{roomId}",
            Type = "authenticated", UseFilename = false, UniqueFilename = true, Overwrite = false
        }, ct);
        if (result.Error is not null) throw new AppException(ErrorCode.CLOUDINARY_UPLOAD_FAILED, ["Không thể lưu ảnh chat. Vui lòng thử lại."]);
        return new(result.PublicId, result.Width, result.Height, result.Bytes);
    }

    public async Task<byte[]> DownloadAsync(string publicId, CancellationToken ct)
    {
        // This signed provider URL stays on the server. Browser requests use the
        // authenticated room endpoint so copied image URLs do not bypass access checks.
        var url = Client().Api.UrlImgUp.Type("authenticated").Signed(true).Secure(true).BuildUrl(publicId);
        using var response = await http.CreateClient("ChatMedia").GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) throw new AppException(ErrorCode.NOT_FOUND, ["Không thể tải ảnh chat."]);
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int length;
        while ((length = await source.ReadAsync(buffer, ct)) > 0)
        {
            if (output.Length + length > 5 * 1024 * 1024) throw new AppException(ErrorCode.VALIDATION_ERROR, ["Ảnh vượt quá dung lượng cho phép."]);
            await output.WriteAsync(buffer.AsMemory(0, length), ct);
        }
        return output.ToArray();
    }

    public async Task DeleteAsync(string publicId, CancellationToken ct)
    {
        var result = await Client().DestroyAsync(new DeletionParams(publicId) { Type = "authenticated", Invalidate = true });
        if (result.Error is not null) throw new AppException(ErrorCode.CLOUDINARY_DELETE_FAILED);
    }
}
