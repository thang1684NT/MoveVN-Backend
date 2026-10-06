using MoveVN.Domain.Enums;

namespace MoveVN.Infrastructure.Persistence.Mongo;

internal static class UserDailyActivityEvents
{
    // Successful sign-ins provide a stable, auditable definition of account activity.
    public static readonly string[] Names =
    [
        nameof(AuthEventType.LoginSucceeded),
        nameof(AuthEventType.GoogleLogin)
    ];

    public static bool Includes(AuthEventType eventType) => eventType is
        AuthEventType.LoginSucceeded or AuthEventType.GoogleLogin;
}
