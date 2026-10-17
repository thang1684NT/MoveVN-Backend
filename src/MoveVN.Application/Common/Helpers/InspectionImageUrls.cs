namespace MoveVN.Application.Common.Helpers;

public static class InspectionImageUrls
{
    // Display-only derivative for legacy captures with large white padding. The evidence URL stays unchanged.
    public static string ForDisplay(string original)
    {
        if (!Uri.TryCreate(original, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.Host.Equals("res.cloudinary.com", StringComparison.OrdinalIgnoreCase)) return original;
        return original.Replace("/image/upload/", "/image/upload/e_trim:10:white/", StringComparison.Ordinal);
    }
}
