using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class AssistantOutboxPayloadProtector(IDataProtectionProvider provider)
{
    private const string Prefix = "mvn-assistant-outbox:v1:";
    private readonly IDataProtector protector = provider.CreateProtector("MoveVN.Assistant.SyncOutbox.v1");
    public string Protect(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > 1024 * 1024) throw new AssistantProviderException("AI_INPUT_TOO_LARGE");
        return Prefix + protector.Protect(json);
    }
    public string Unprotect(string value)
    {
        if (value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            try { return protector.Unprotect(value[Prefix.Length..]); }
            catch (CryptographicException) { throw new AssistantProviderException("AI_STATE_SYNC_PENDING"); }
        }
        if (value.TrimStart().StartsWith('[')) return value; // Reader-first compatibility release.
        throw new AssistantProviderException("AI_STATE_SYNC_PENDING");
    }
}
