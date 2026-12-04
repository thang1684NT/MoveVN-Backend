using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MoveVN.Infrastructure.Services;

// Stored inside authenticated ciphertext. No account, host, credentials or signature.
public sealed record CloudinaryDocumentReference(string ResourceType, string DeliveryType,
    string PublicId, string? Version, string? Format, string? Transformation = null)
{
    public const string Prefix = "cldref1:";
    // True for a normalized reference, a Cloudinary URL, or a relative versioned path.
    // A bare public id is intentionally excluded because it has no version metadata.
    public static bool IsReferenceLike(string value)
        => value.StartsWith(Prefix, StringComparison.Ordinal)
            || value.StartsWith("https://res.cloudinary.com/", StringComparison.Ordinal)
            || value.StartsWith("http://res.cloudinary.com/", StringComparison.Ordinal)
            || Regex.IsMatch(value, @"^v\d+/");
    [System.Text.Json.Serialization.JsonIgnore]
    public string RelativePath => (Version is null ? "" : $"v{Version}/") + PublicId
        + (Format is null ? "" : $".{Format}");
    public string Encode() => Prefix + JsonSerializer.Serialize(this);
    [System.Text.Json.Serialization.JsonIgnore]
    public string Key => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        (this with { Transformation = null }).Encode())));

    public static CloudinaryDocumentReference Parse(string value, string cloudName, string? publicId = null)
    {
        CloudinaryDocumentReference result;
        if (value.StartsWith(Prefix, StringComparison.Ordinal))
            result = JsonSerializer.Deserialize<CloudinaryDocumentReference>(value[Prefix.Length..])
                ?? throw new FormatException("Invalid document metadata.");
        else
        {
            string resource = "image", delivery = "upload", path;
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
            {
                if (uri.Scheme is not ("https" or "http") || uri.Host != "res.cloudinary.com"
                    || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                    throw new FormatException("Unsupported document origin.");
                var segments = uri.AbsolutePath.TrimStart('/').Split('/');
                if (segments.Length < 4 || segments[0] != cloudName)
                    throw new FormatException("Document belongs to another cloud.");
                resource = segments[1]; delivery = segments[2];
                path = Uri.UnescapeDataString(string.Join('/', segments.Skip(3)));
            }
            else
            {
                if (!Regex.IsMatch(value, @"^v\d+/"))
                    throw new FormatException("Relative document reference needs explicit version/metadata.");
                path = value;
            }
            // A delivery signature is transient and must never be persisted.
            path = Regex.Replace(path, @"^s--[A-Za-z0-9_-]+--/", "");
            var version = Regex.Match(path, @"(?:^|/)v(\d+)/");
            string? transform = null, versionNumber = null;
            if (version.Success)
            {
                transform = version.Index == 0 ? null : path[..version.Index];
                versionNumber = version.Groups[1].Value;
                path = path[(version.Index + version.Length)..];
            }
            else if (path.Split('/')[0].Contains('_') && path.Contains('/'))
                throw new FormatException("Unversioned transformation requires verified metadata.");
            var extension = Regex.Match(path, @"\.([A-Za-z0-9]{1,10})$");
            var format = extension.Success ? extension.Groups[1].Value : null;
            var id = extension.Success && resource != "raw" ? path[..extension.Index] : path;
            result = new(resource, delivery, id, versionNumber, resource == "raw" ? null : format, transform);
        }
        if (result.ResourceType is not ("image" or "raw" or "video")
            || result.DeliveryType is not ("upload" or "private" or "authenticated")
            || string.IsNullOrWhiteSpace(result.PublicId) || result.PublicId.StartsWith('/')
            || result.PublicId.Split('/').Any(s => s is "." or ".." || s.Length == 0)
            || result.PublicId.IndexOfAny(['?', '#', '\\', '\r', '\n']) >= 0
            || (result.Version is not null && !Regex.IsMatch(result.Version, @"^\d+$")))
            throw new FormatException("Invalid document metadata.");
        if (!string.IsNullOrEmpty(publicId) && publicId != result.PublicId)
            throw new FormatException("Document URL and public id disagree.");
        return result;
    }
}
