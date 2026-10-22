using FluentAssertions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using Xunit;

namespace MoveVN.Tests;

public class InspectionPhotoRulesTests
{
    private static InspectionImageUpload Upload(byte[] bytes, DateTime? capturedAt, string name = "photo.jpg")
        => new() { Content = new MemoryStream(bytes), FileName = name, CapturedAt = capturedAt };

    private static byte[] GarbageBytes() => new byte[] { 1, 2, 3 };

    /// <summary>JPEG toi thieu co EXIF DateTimeOriginal (wall-time VN).</summary>
    private static byte[] ExifJpeg(DateTime vietnamWallTime)
    {
        var stamp = vietnamWallTime.ToString("yyyy:MM:dd HH:mm:ss") + "\0";
        var stampBytes = System.Text.Encoding.ASCII.GetBytes(stamp);
        var tiff = new List<byte>();
        // TIFF header: little-endian, IFD0 o offset 8.
        tiff.AddRange(new byte[] { (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00 });
        // IFD0: 1 entry tro toi SubIFD (tag 0x8769) nam o offset 26.
        tiff.AddRange(new byte[] { 0x01, 0x00 });
        tiff.AddRange(new byte[] { 0x69, 0x87, 0x04, 0x00, 0x01, 0x00, 0x00, 0x00, 0x1A, 0x00, 0x00, 0x00 });
        tiff.AddRange(new byte[] { 0x00, 0x00, 0x00, 0x00 });
        // SubIFD o offset 26: DateTimeOriginal (0x9003), ASCII, du lieu o offset 44.
        tiff.AddRange(new byte[] { 0x01, 0x00 });
        tiff.AddRange(new byte[] { 0x03, 0x90, 0x02, 0x00, 0x14, 0x00, 0x00, 0x00, 0x2C, 0x00, 0x00, 0x00 });
        tiff.AddRange(new byte[] { 0x00, 0x00, 0x00, 0x00 });
        tiff.AddRange(stampBytes);
        var app1 = new List<byte> { (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00 };
        app1.AddRange(tiff);
        var segmentLength = app1.Count + 2;
        var jpeg = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE1, (byte)(segmentLength >> 8), (byte)(segmentLength & 0xFF) };
        jpeg.AddRange(app1);
        jpeg.AddRange(new byte[] { 0xFF, 0xD9 });
        return jpeg.ToArray();
    }

    private static DateTime VietnamNow() => DateTime.UtcNow.AddHours(7);

    [Fact]
    public void RecentClaimWithoutExif_Passes()
    {
        var images = new[] { Upload(GarbageBytes(), DateTime.UtcNow.AddMinutes(-10)) };
        InspectionPhotoRules.ValidateCaptureTimes(images, DateTime.UtcNow).Should().BeNull();
    }

    [Fact]
    public void OldClaimWithoutExif_IsRejected()
    {
        var images = new[] { Upload(GarbageBytes(), DateTime.UtcNow.AddHours(-25)) };
        InspectionPhotoRules.ValidateCaptureTimes(images, DateTime.UtcNow).Should().Contain("24 giờ");
    }

    [Fact]
    public void MissingClaimWithoutExif_IsRejected()
    {
        var images = new[] { Upload(GarbageBytes(), null) };
        InspectionPhotoRules.ValidateCaptureTimes(images, DateTime.UtcNow).Should().Contain("thiếu thời gian chụp");
    }

    [Fact]
    public void FutureClaim_IsRejected()
    {
        var images = new[] { Upload(GarbageBytes(), DateTime.UtcNow.AddHours(1)) };
        InspectionPhotoRules.ValidateCaptureTimes(images, DateTime.UtcNow).Should().Contain("không hợp lệ");
    }

    [Fact]
    public void FreshExif_PassesWithoutClaim()
    {
        var images = new[] { Upload(ExifJpeg(VietnamNow().AddHours(-1)), null) };
        InspectionPhotoRules.ValidateCaptureTimes(images, DateTime.UtcNow).Should().BeNull();
    }

    [Fact]
    public void StaleExif_IsRejectedEvenWithFreshClaim()
    {
        var images = new[] { Upload(ExifJpeg(VietnamNow().AddDays(-2)), DateTime.UtcNow) };
        InspectionPhotoRules.ValidateCaptureTimes(images, DateTime.UtcNow).Should().Contain("24 giờ");
    }

    [Fact]
    public void MismatchedExifAndClaim_IsRejected()
    {
        var images = new[] { Upload(ExifJpeg(VietnamNow().AddMinutes(-10)), DateTime.UtcNow.AddDays(-3)) };
        InspectionPhotoRules.ValidateCaptureTimes(images, DateTime.UtcNow).Should().Contain("không khớp");
    }
}
