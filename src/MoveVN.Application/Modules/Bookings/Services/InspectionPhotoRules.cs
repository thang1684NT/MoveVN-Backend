using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MoveVN.Application.Modules.Bookings.DTOs;

namespace MoveVN.Application.Modules.Bookings.Services;

/// <summary>
/// Chong anh thu vien gia gio chup o bien ban check-in/check-out.
/// Chuan gio chup tu EXIF (neu file goc con) hoac khai bao capturedAt cua client,
/// roi doi chieu voi gio he thong (server).
/// </summary>
public static class InspectionPhotoRules
{
    public const int MaxPhotos = 20;
    public static readonly IReadOnlySet<string> PhotoCategories = new HashSet<string>(StringComparer.Ordinal)
    {
        "Front", "Rear", "Left", "Right", "FrontLeft", "FrontRight", "RearLeft", "RearRight",
        "Dashboard", "Interior", "Damage", "Other"
    };

    // Categories describe the user's choice; they never make a camera angle mandatory.
    public static string? ValidateCategories(IReadOnlyCollection<InspectionImageUpload> images)
        => images.Any(image => image.PhotoCategory is not null && !PhotoCategories.Contains(image.PhotoCategory))
            ? "Góc chụp ảnh không hợp lệ." : null;

    /// <summary>Anh chup qua han nay thi bat buoc chup lai.</summary>
    public static readonly TimeSpan MaxPhotoAge = TimeSpan.FromHours(24);

    /// <summary>Du di cho clock-skew khi gio chup sau gio server.</summary>
    private static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    /// <summary>EXIF va khai bao lech qua muc nay thi coi nhu khai gian.</summary>
    private static readonly TimeSpan MismatchTolerance = TimeSpan.FromMinutes(30);

    /// <summary>EXIF khong co mui gio; san pham chi chay o VN (UTC+7).</summary>
    private static readonly TimeSpan AssumedCameraOffset = TimeSpan.FromHours(7);

    /// <summary>Tra loi nhan xac thuc dau tien, null nghia la dat.</summary>
    public static string? ValidateCaptureTimes(IReadOnlyCollection<InspectionImageUpload> images, DateTime nowUtc, bool requireRecentCapture = true)
    {
        // Library uploads are allowed when the handover flow opts out of camera-only capture.
        if (!requireRecentCapture) return null;
        var index = 0;
        foreach (var image in images)
        {
            index += 1;
            var label = $"Ảnh {index}";
            var hasBytes = HasContent(image.Content);
            var exifUtc = hasBytes ? TryReadExifUtc(image.Content) : null;
            if (hasBytes) TryReset(image.Content);
            if (!hasBytes && image.CapturedAt == null) continue;
            var claimedUtc = ToUtc(image.CapturedAt);
            var effective = exifUtc ?? claimedUtc;
            if (effective == null)
                return $"{label}: thiếu thời gian chụp. Hãy chụp trực tiếp bằng camera, không dùng ảnh thư viện.";
            if (effective > nowUtc + FutureTolerance)
                return $"{label}: thời gian chụp không hợp lệ (sau giờ hệ thống). Hãy chụp lại trực tiếp bằng camera.";
            if (nowUtc - effective > MaxPhotoAge)
                return $"{label}: ảnh chụp đã quá 24 giờ. Hãy chụp lại trực tiếp bằng camera.";
            if (exifUtc != null && claimedUtc != null && (exifUtc.Value - claimedUtc.Value).Duration() > MismatchTolerance)
                return $"{label}: thời gian chụp trong ảnh không khớp khai báo. Hãy chụp lại trực tiếp bằng camera.";
        }

        return null;
    }

    private static bool HasContent(Stream? content)
    {
        try
        {
            return content != null && content.CanRead && content.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static void TryReset(Stream content)
    {
        try
        {
            if (content.CanSeek) content.Position = 0;
        }
        catch
        {
            // Bo qua: ben goi se xu ly stream theo cach cua no.
        }
    }

    private static DateTime? TryReadExifUtc(Stream content)
    {
        try
        {
            var directories = ImageMetadataReader.ReadMetadata(content);
            var subIfd = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            if (subIfd != null)
            {
                if (subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var original))
                    return AssumeVietnamTime(original);
                if (subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeDigitized, out var digitized))
                    return AssumeVietnamTime(digitized);
            }
        }
        catch
        {
            // Khong phai anh hoac khong co EXIF: de phia duoi xu ly theo khai bao.
        }

        return null;
    }

    private static DateTime AssumeVietnamTime(DateTime wallTime)
        => new DateTime(wallTime.Ticks, DateTimeKind.Utc).Subtract(AssumedCameraOffset);

    private static DateTime? ToUtc(DateTime? value)
    {
        if (value == null) return null;
        return value.Value.Kind == DateTimeKind.Utc ? value.Value : value.Value.ToUniversalTime();
    }
}
