namespace MoveVN.Application.Modules.Auth.DTOs;

using System.Text.Json.Serialization;

public class GoogleLoginRequest
{
    /// <summary>
    /// Google ID token (JWT) — luồng chuẩn. Backend verify chữ ký + aud + exp + email_verified.
    /// </summary>
    public string IdToken { get; set; } = string.Empty;

    /// <summary>
    /// Luồng cũ (access_token userinfo). Giữ để tương thích Mobile/FE chưa nâng cấp,
    /// sẽ bị loại bỏ. Nếu gửi cả hai, backend ưu tiên <see cref="IdToken"/>.
    /// </summary>
    public string AccessToken { get; set; } = string.Empty;

    [JsonIgnore]
    public string? IpAddress { get; set; }

    [JsonIgnore]
    public string? UserAgent { get; set; }
}
