namespace MoveVN.Application.Modules.Promotions.Services;

/// <summary>
/// Authenticated actor passed into promotion commands. Owner identity is always
/// taken from the token/controller, never from the request body.
/// </summary>
public readonly record struct PromotionActor(string Role, long UserId)
{
    public bool IsAdmin => string.Equals(Role, "Admin", StringComparison.Ordinal);
    public bool IsOwner => string.Equals(Role, "Owner", StringComparison.Ordinal);

    public static PromotionActor Admin(long userId = 0) => new("Admin", userId);
    public static PromotionActor Owner(long userId) => new("Owner", userId);
}
