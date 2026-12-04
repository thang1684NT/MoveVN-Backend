using Microsoft.EntityFrameworkCore;
using MoveVN.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Documents.Interfaces;

namespace MoveVN.Infrastructure.Services;

/// <summary>
/// Downloads document images from the configured Cloudinary account. The provider URL never
/// leaves this class: clients only receive the image bytes from the authenticated endpoint.
/// </summary>
public sealed class CloudinaryDocumentImageStorage : IDocumentImageStorage
{
    private const int MaxBytes = 10 * 1024 * 1024;
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(20);
    private static readonly string[] AllowedContentTypes = ["image/jpeg", "image/png", "image/webp"];

    private readonly AppDbContext? _db;
    private readonly IEncryptionService? _encryption;
    private readonly ICloudinaryService _cloudinary;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;

    public CloudinaryDocumentImageStorage(
        ICloudinaryService cloudinary,
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration, AppDbContext? db = null, IEncryptionService? encryption = null)
    {
        _cloudinary = cloudinary;
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _db = db;
        _encryption = encryption;
    }

    public async Task<DocumentImageContent> LoadAsync(string? publicId, string? url, CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(DownloadTimeout);

            var client = _httpClientFactory.CreateClient("DocumentMedia");
            var targets = (await _cloudinary.GetDocumentUrlsAsync(publicId, url, timeout.Token)).ToList();
            if (_db is not null && _encryption is not null && !string.IsNullOrWhiteSpace(url)
                && CloudinaryDocumentReference.IsReferenceLike(url))
            {
                var sourceReference = CloudinaryDocumentReference.Parse(url, _configuration["CLOUDINARY_CLOUD_NAME"] ?? "", publicId);
                var mapping = await _db.Set<DocumentAssetMigration>().AsNoTracking()
                    .SingleOrDefaultAsync(x => x.SourceKey == sourceReference.Key, timeout.Token);
                if (mapping is not null)
                {
                    var migrated = _encryption.Decrypt(mapping.Reference);
                    targets.InsertRange(0, await _cloudinary.GetDocumentUrlsAsync(publicId, migrated, timeout.Token));
                }
            }
            HttpResponseMessage? downloaded = null;
            foreach (var target in targets.Distinct())
            {
                if (!TryNormalize(target, out var uri)) continue;
                var candidate = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (candidate.IsSuccessStatusCode) { downloaded = candidate; break; }
                candidate.Dispose();
            }
            using var response = downloaded ?? throw new AppException(ErrorCode.NOT_FOUND);

            if (response.Content.Headers.ContentLength > MaxBytes)
                throw new AppException(ErrorCode.NOT_FOUND, ["Ảnh giấy tờ vượt quá dung lượng cho phép."]);

            var contentType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
            if (contentType is null || !AllowedContentTypes.Contains(contentType))
                throw new AppException(ErrorCode.NOT_FOUND, ["Ảnh giấy tờ không hợp lệ."]);

            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(buffer, timeout.Token)) > 0)
            {
                if (output.Length + read > MaxBytes)
                    throw new AppException(ErrorCode.NOT_FOUND, ["Ảnh giấy tờ vượt quá dung lượng cho phép."]);
                output.Write(buffer, 0, read);
            }

            if (output.Length == 0)
                throw new AppException(ErrorCode.NOT_FOUND, ["Không tìm thấy ảnh giấy tờ."]);

            return new DocumentImageContent(output.ToArray(), contentType);
        }
        catch (AppException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Do not leak provider details to callers.
            throw new AppException(ErrorCode.NOT_FOUND, ["Không tải được ảnh giấy tờ."]);
        }
    }

    private bool TryNormalize(string? value, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value, UriKind.Absolute, out var parsed))
            return false;
        if (!string.Equals(parsed.Host, "res.cloudinary.com", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!parsed.IsDefaultPort || !string.IsNullOrEmpty(parsed.UserInfo))
            return false;
        if (parsed.Scheme is not ("https" or "http"))
            return false;

        var cloudName = _configuration["CLOUDINARY_CLOUD_NAME"];
        if (string.IsNullOrWhiteSpace(cloudName))
            return false;
        if (!parsed.AbsolutePath.StartsWith($"/{cloudName}/image/", StringComparison.Ordinal))
            return false;

        uri = parsed.Scheme == Uri.UriSchemeHttps
            ? parsed
            : new UriBuilder(parsed) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri;
        return true;
    }
}
