namespace MoveVN.Application.Modules.Auth;

/// <summary>
/// Google OAuth client id chốt 1 lần lúc startup (sau <c>WebApplication.Build</c>,
/// nơi đã chứng minh đọc được từ .env), thay vì đọc <c>IConfiguration</c> lúc request.
/// Giá trị đọc trước Build có thể null do provider chưa sẵn sàng.
/// </summary>
public sealed class GoogleAuthOptions
{
    public string? ClientId { get; set; }
}
