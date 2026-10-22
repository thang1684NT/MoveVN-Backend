using System.Collections.Concurrent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;

namespace MoveVN.Infrastructure.Services;

public sealed class InspectionPdfImageLoader(HttpClient http, IConfiguration config, ILogger<InspectionPdfImageLoader> logger) : IInspectionPdfImageLoader
{
    private const int MaxBytes = 10 * 1024 * 1024;
    public async Task<IReadOnlyDictionary<long, byte[]>> LoadAsync(InspectionReportResponse report, CancellationToken ct = default)
    {
        var images = new ConcurrentDictionary<long, byte[]>();
        await Parallel.ForEachAsync(report.Images, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct }, async (image, token) =>
        {
            if (!Allowed(image.ImageUrl)) return;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            foreach (var url in new[] { InspectionImageUrls.ForDisplay(image.ImageUrl), image.ImageUrl }.Distinct())
            {
                try
                {
                    using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                    response.EnsureSuccessStatusCode();
                    if (response.Content.Headers.ContentLength > MaxBytes) continue;
                    if (response.Content.Headers.ContentType?.MediaType is not ("image/jpeg" or "image/png" or "image/webp")) continue;
                    await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
                    using var buffer = new MemoryStream();
                    var chunk = new byte[16384];
                    int read;
                    while ((read = await source.ReadAsync(chunk, timeout.Token)) > 0)
                    {
                        if (buffer.Length + read > MaxBytes) throw new InvalidDataException("Inspection image too large.");
                        buffer.Write(chunk, 0, read);
                    }
                    var bytes = buffer.ToArray();
                    using var decoded = QuestPDF.Infrastructure.Image.FromBinaryData(bytes);
                    images[image.Id] = bytes;
                    break;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { logger.LogWarning(ex, "Cannot embed inspection image {ImageId}", image.Id); }
            }
        });
        return images;
    }
    private bool Allowed(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.Host.Equals("res.cloudinary.com", StringComparison.OrdinalIgnoreCase) && uri.IsDefaultPort &&
        string.IsNullOrEmpty(uri.UserInfo) && !string.IsNullOrWhiteSpace(config["CLOUDINARY_CLOUD_NAME"]) &&
        uri.AbsolutePath.StartsWith($"/{config["CLOUDINARY_CLOUD_NAME"]}/image/upload/", StringComparison.Ordinal);
}
