using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;

namespace MoveVN.Infrastructure.Services;

public class HttpImageDownloader : IImageDownloader
{
    private readonly MoveVN.Application.Modules.Documents.Interfaces.IDocumentImageStorage? _documents;
    private readonly IHttpClientFactory _httpClientFactory;

    public HttpImageDownloader(IHttpClientFactory httpClientFactory, MoveVN.Application.Modules.Documents.Interfaces.IDocumentImageStorage? documents = null)
    {
        _httpClientFactory = httpClientFactory;
        _documents = documents;
    }

    public async Task<byte[]> DownloadAsync(string url, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_documents is not null) return (await _documents.LoadAsync(null, url, cancellationToken)).Content;
            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(60);
            return await client.GetByteArrayAsync(url, cancellationToken);
        }
        catch (Exception ex)
        {
            throw new AppException(ErrorCode.INTERNAL_SERVER_ERROR, [$"Không tải được ảnh để chạy OCR ({ex.GetType().Name})."]);
        }
    }
}
