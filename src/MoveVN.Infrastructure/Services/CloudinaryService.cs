using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoveVN.Infrastructure.Persistence;
using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;

namespace MoveVN.Infrastructure.Services;

public class CloudinaryService : ICloudinaryService
{
    private readonly IServiceScopeFactory? _scopes;
    private readonly IEncryptionService _encryption;
    private readonly Cloudinary _cloudinary;
    private readonly bool _authenticatedDocuments;
    private readonly string _cloudName;

    public CloudinaryService(IConfiguration configuration, IServiceScopeFactory? scopes = null)
    {
        _scopes = scopes;
        _encryption = new AesEncryptionService(configuration);
        var cloudName = configuration["CLOUDINARY_CLOUD_NAME"];
        _cloudName = cloudName ?? "";
        _authenticatedDocuments = string.Equals(configuration["DOCUMENT_UPLOAD_AUTHENTICATED"], "true", StringComparison.OrdinalIgnoreCase);
        if (_authenticatedDocuments && !string.Equals(configuration["ENCRYPTION_WRITE_GCM"], "true", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Authenticated document uploads require GCM writers.");
        var apiKey = configuration["CLOUDINARY_API_KEY"];
        var apiSecret = configuration["CLOUDINARY_API_SECRET"];

        if (string.IsNullOrWhiteSpace(cloudName) || string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(apiSecret))
        {
            throw new InvalidOperationException("Cloudinary is not configured. Set CLOUDINARY_CLOUD_NAME, CLOUDINARY_API_KEY, and CLOUDINARY_API_SECRET.");
        }

        var account = new Account(cloudName, apiKey, apiSecret);
        _cloudinary = new Cloudinary(account);
    }

    public async Task<CloudinaryUploadResult> UploadAsync(Stream fileStream, string fileName, string folder, CancellationToken cancellationToken = default)
    {
        var uploadParams = new ImageUploadParams
        {
            File = new FileDescription(fileName, fileStream),
            Folder = folder,
            Type = _authenticatedDocuments && IsDocument(folder) ? "authenticated" : "upload",
            UseFilename = false,
            UniqueFilename = true,
            Overwrite = false
        };

        var result = await _cloudinary.UploadAsync(uploadParams, cancellationToken);

        if (result.Error is not null)
        {
            throw new AppException(ErrorCode.CLOUDINARY_UPLOAD_FAILED, ["Cloudinary operation failed."]);
        }

        return new CloudinaryUploadResult(
            result.PublicId,
            result.SecureUrl.AbsoluteUri,
            result.Width,
            result.Height,
            result.Bytes);
    }

    public async Task<CloudinaryUploadResult> UploadWithPublicIdAsync(Stream fileStream, string fileName, string publicId, CancellationToken cancellationToken = default)
    {
        var uploadParams = new ImageUploadParams
        {
            File = new FileDescription(fileName, fileStream),
            PublicId = IsDocument(publicId) ? publicId + "/" + Guid.NewGuid().ToString("N") : publicId,
            Type = _authenticatedDocuments && IsDocument(publicId) ? "authenticated" : "upload",
            UseFilename = false,
            UniqueFilename = false,
            Overwrite = !IsDocument(publicId)
        };

        var result = await _cloudinary.UploadAsync(uploadParams, cancellationToken);

        if (result.Error is not null)
        {
            throw new AppException(ErrorCode.CLOUDINARY_UPLOAD_FAILED, ["Cloudinary operation failed."]);
        }

        return new CloudinaryUploadResult(
            result.PublicId,
            result.SecureUrl.AbsoluteUri,
            result.Width,
            result.Height,
            result.Bytes);
    }

    private static bool IsDocument(string path) => path.StartsWith("movevn/private/", StringComparison.Ordinal);

    public Task<IReadOnlyList<string>> GetDocumentUrlsAsync(string? publicId, string? reference, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reference) && publicId?.StartsWith(CloudinaryDocumentReference.Prefix, StringComparison.Ordinal) == true)
        {
            reference = publicId;
            publicId = null;
        }
        // A legacy third-party URL cannot be signed. When a Cloudinary public id is also
        // present, use it instead of making the document unreadable.
        if (!string.IsNullOrWhiteSpace(reference) && !CloudinaryDocumentReference.IsReferenceLike(reference))
        {
            if (string.IsNullOrWhiteSpace(publicId)) throw new FormatException("Unsupported document reference.");
            reference = null;
        }
        // A bare historical public id has no version; only that existing legacy case uses defaults.
        var item = !string.IsNullOrWhiteSpace(reference)
            ? CloudinaryDocumentReference.Parse(reference, _cloudName, publicId)
            : new CloudinaryDocumentReference("image", "upload", publicId ?? throw new FormatException("Missing reference."), null, null);
        return Task.FromResult<IReadOnlyList<string>>(new[] { BuildDocumentUrl(item) });
    }

    public string BuildDocumentUrl(CloudinaryDocumentReference item, bool signed = true)
    {
        var builder = _cloudinary.Api.UrlImgUp.Secure(true).ResourceType(item.ResourceType)
            .Action(item.DeliveryType).Signed(signed);
        if (item.Version is not null) builder = builder.Version(item.Version);
        if (item.Format is not null) builder = builder.Format(item.Format);
        if (item.Transformation is not null) builder = builder.Transform(new Transformation().RawTransformation(item.Transformation));
        return builder.BuildUrl(item.PublicId);
    }

    public Task<string> GetSignedUrlAsync(string publicId, int expiryMinutes = 60)
    {
        try
        {
            var url = _cloudinary.Api.UrlImgUp
                .ResourceType("image")
                .Signed(true)
                .BuildUrl(publicId);

            return Task.FromResult(url);
        }
        catch (Exception)
        {
            throw new AppException(ErrorCode.CLOUDINARY_SIGNED_URL_FAILED);
        }
    }

    public async Task<bool> TryDeleteDocumentAsync(string? publicId, string? reference, CancellationToken cancellationToken = default)
    {
        // Never guess a delivery type from a bare public id. History remains retained while any row references it.
        if (_scopes is null || string.IsNullOrEmpty(reference)) return false;
        var item = CloudinaryDocumentReference.Parse(_encryption.Decrypt(reference)!, _cloudName, _encryption.Decrypt(publicId));
        if (item.Version is null) return false;
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        bool Matches(string? id, string? url)
        {
            if (_encryption.Decrypt(id) == item.PublicId) return true;
            var value = _encryption.Decrypt(url);
            if (string.IsNullOrEmpty(value)) return false;
            // Unknown historical references fail closed instead of allowing deletion.
            return CloudinaryDocumentReference.Parse(value, _cloudName).PublicId == item.PublicId;
        }
        var requests = await db.VerificationRequests.AsNoTracking().Select(x => new { x.FrontImagePublicId, x.FrontImageUrl, x.BackImagePublicId, x.BackImageUrl, x.SelfieUrl }).ToListAsync(cancellationToken);
        if (requests.Any(x => Matches(x.FrontImagePublicId, x.FrontImageUrl) || Matches(x.BackImagePublicId, x.BackImageUrl) || Matches(null, x.SelfieUrl))) return false;
        var licenses = await db.CustomerDriverLicenses.AsNoTracking().Select(x => new { x.FrontImagePublicId, x.FrontImageUrl }).ToListAsync(cancellationToken);
        if (licenses.Any(x => Matches(x.FrontImagePublicId, x.FrontImageUrl))) return false;
        var documents = await db.VehicleDocuments.AsNoTracking().Select(x => new { x.FilePublicId, x.FileUrl }).ToListAsync(cancellationToken);
        if (documents.Any(x => Matches(x.FilePublicId, x.FileUrl))) return false;
        // Migration mappings and historical snapshots retain their assets until separately reviewed.
        if (await db.Set<DocumentAssetMigration>().AnyAsync(cancellationToken) || await db.Contracts.AnyAsync(cancellationToken)) return false;
        var resource = item.ResourceType switch { "image" => ResourceType.Image, "raw" => ResourceType.Raw, "video" => ResourceType.Video, _ => throw new FormatException() };
        var current = await _cloudinary.GetResourceAsync(new GetResourceParams(item.PublicId) { Type = item.DeliveryType, ResourceType = resource }, cancellationToken);
        if (current.Error is not null || current.Version != item.Version || !DateTimeOffset.TryParse(current.CreatedAt, out var createdAt) || createdAt > DateTimeOffset.UtcNow.AddDays(-1)) return false;
        // Only unreferenced assets older than upload-ticket lifetime can reach this operation.
        var result = await _cloudinary.DestroyAsync(new DeletionParams(item.PublicId) { Type = item.DeliveryType, ResourceType = resource, Invalidate = true }).WaitAsync(cancellationToken);
        if (result.Error is not null) throw new AppException(ErrorCode.CLOUDINARY_DELETE_FAILED);
        return result.Result == "ok";
    }

    public async Task DeleteAsync(string publicId, CancellationToken cancellationToken = default)
    {
        if (IsDocument(publicId)) throw new InvalidOperationException("Use reference-aware document cleanup.");
        var deleteParams = new DeletionParams(publicId);
        var result = await _cloudinary.DestroyAsync(deleteParams);

        if (result.Error is not null)
        {
            throw new AppException(ErrorCode.CLOUDINARY_DELETE_FAILED, ["Cloudinary operation failed."]);
        }
    }
}
