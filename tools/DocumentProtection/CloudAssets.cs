using System.Net;
using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using MoveVN.Infrastructure.Services;

namespace DocumentProtection;

public sealed class CloudAssets : IDisposable
{
    private readonly Cloudinary _cloud;
    private readonly CloudinaryService _urls;
    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(25) };
    public CloudAssets(Options options)
    {
        _cloud = new(new Account(options.Configuration["CLOUDINARY_CLOUD_NAME"], options.Configuration["CLOUDINARY_API_KEY"], options.Configuration["CLOUDINARY_API_SECRET"]));
        _urls = new(options.Configuration);
    }
    private static ResourceType Resource(string value) => value switch
    { "image" => ResourceType.Image, "raw" => ResourceType.Raw, "video" => ResourceType.Video, _ => throw new FormatException() };

    public async Task<GetResourceResult?> InspectAsync(CloudinaryDocumentReference reference, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var result = await _cloud.GetResourceAsync(new GetResourceParams(reference.PublicId)
                    { ResourceType = Resource(reference.ResourceType), Type = reference.DeliveryType }, ct);
                if (result.StatusCode == HttpStatusCode.NotFound) return null;
                if (result.Error is null) return result;
                if (attempt >= 3 || ((int)result.StatusCode is not (420 or 429) && (int)result.StatusCode < 500))
                    throw new InvalidOperationException("Cloud metadata request failed.");
            }
            catch (HttpRequestException) when (attempt < 3) { }
            await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt + 1)), ct);
        }
    }

    public static CloudinaryDocumentReference Reference(GetResourceResult result, string? transformation = null)
        => new(result.ResourceType.ToString().ToLowerInvariant(), result.Type, result.PublicId, result.Version, result.ResourceType == ResourceType.Raw ? null : result.Format, transformation);

    public async Task<AssetChange> InventoryAsync(CloudinaryDocumentReference source, CancellationToken ct)
    {
        var found = await InspectAsync(source, ct);
        if (found is null) return new(source, null, "", "Missing");
        if (source.Version is null || source.Version != found.Version || source.Format != (source.ResourceType == "raw" ? null : found.Format))
            return new(source, null, found.AssetId, "AmbiguousVersion");
        return new(source, source.DeliveryType == "authenticated" ? source : null, found.AssetId,
            source.DeliveryType == "authenticated" ? "Authenticated" : "Public");
    }

    public async Task<CloudinaryDocumentReference> MigrateAsync(AssetChange item, CancellationToken ct)
    {
        var targetIdentity = item.Source with { DeliveryType = "authenticated" };
        var target = await InspectAsync(targetIdentity, ct);
        var original = item.Source.DeliveryType == "authenticated" ? target : await InspectAsync(item.Source, ct);
        if (target is not null)
        {
            if (target.AssetId != item.AssetId || (original is not null && item.Source.DeliveryType != "authenticated"))
                throw new InvalidOperationException("Target conflict; never overwrite.");
            return Reference(target, item.Source.Transformation);
        }
        if (original is null || original.AssetId != item.AssetId || original.Version != item.Source.Version)
            throw new InvalidOperationException("Asset identity/version changed since backup.");
        // A failed response can mean a successful remote rename. Resume inspects both types first.
        var renamed = await RetryCloudAsync(attempt => _cloud.RenameAsync(new RenameParams(item.Source.PublicId, item.Source.PublicId)
        {
            ResourceType = Resource(item.Source.ResourceType), Type = item.Source.DeliveryType,
            ToType = "authenticated", Invalidate = true, Overwrite = false
        }, ct), result => result.Error is not null && IsTransient(result.StatusCode), ct);
        if (renamed.Error is not null) throw new InvalidOperationException("Rename needs reconciliation.");
        target = await InspectAsync(targetIdentity, ct);
        if (target?.AssetId != item.AssetId) throw new InvalidOperationException("Renamed asset identity mismatch.");
        return Reference(target!, item.Source.Transformation);
    }

    private static bool IsTransient(HttpStatusCode status)
        => status is HttpStatusCode.TooManyRequests or (HttpStatusCode)420 || (int)status >= 500;

    private static async Task<T> RetryCloudAsync<T>(Func<int, Task<T>> action, Func<T, bool> retry,
        CancellationToken ct, int maxAttempts = 4)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var result = await action(attempt);
                if (!retry(result) || attempt + 1 >= maxAttempts) return result;
            }
            catch (HttpRequestException) when (attempt + 1 < maxAttempts) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested && attempt + 1 < maxAttempts) { }
            ct.ThrowIfCancellationRequested();
            await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt + 1))
                + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 500)), ct);
        }
    }

    public async Task<byte[]> DownloadAsync(CloudinaryDocumentReference reference, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var response = await _http.GetAsync(_urls.BuildDocumentUrl(reference), HttpCompletionOption.ResponseHeadersRead, ct);
                if (IsTransient(response.StatusCode) && attempt < 3)
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt + 1)), ct);
                    continue;
                }
                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 10 * 1024 * 1024)
                    throw new InvalidOperationException("Asset download failed or exceeds document size limit.");
                var contentType = response.Content.Headers.ContentType?.MediaType;
                if (reference.ResourceType == "image" && contentType is not ("image/jpeg" or "image/png" or "image/webp"))
                    throw new InvalidOperationException("Unsupported document media type.");
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var output = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(buffer, ct)) != 0)
                {
                    if (output.Length + read > 10 * 1024 * 1024) throw new InvalidOperationException("Asset size limit exceeded.");
                    output.Write(buffer, 0, read);
                }
                if (output.Length == 0) throw new InvalidOperationException("Empty document.");
                return output.ToArray();
            }
            catch (HttpRequestException) when (attempt < 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt + 1)), ct);
            }
        }
    }

    public async Task<bool> IsDeniedAsync(CloudinaryDocumentReference reference, CancellationToken ct)
    {
        using var response = await _http.GetAsync(_urls.BuildDocumentUrl(reference, false), HttpCompletionOption.ResponseHeadersRead, ct);
        return response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound;
    }

    public async Task<bool> IsUrlDeniedAsync(string url, CancellationToken ct)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        return response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound;
    }
    public void Dispose() => _http.Dispose();
}
