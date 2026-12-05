using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace MoveVN.Infrastructure.Services;

public class AuditExecutionContext(IHttpContextAccessor accessor)
{
    private readonly Dictionary<(string Type, long Id), int> _suppressed = [];

    public bool IsCaptureSuppressed(string entityType, long entityId)
        => _suppressed.ContainsKey((entityType, entityId));

    public IDisposable SuppressAutomaticCapture(string entityType, long entityId)
    {
        var key = (entityType, entityId);
        _suppressed[key] = _suppressed.GetValueOrDefault(key) + 1;
        return new CaptureScope(() =>
        {
            if (_suppressed[key] == 1) _suppressed.Remove(key);
            else _suppressed[key]--;
        });
    }

    private sealed class CaptureScope(Action release) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            release();
        }
    }

    public long? ActorId => long.TryParse(accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? accessor.HttpContext?.User.FindFirstValue("sub"), out var id) && id > 0 ? id : null;
    public string ActorRole => new[] { "Admin", "Staff", "Owner", "Customer" }.FirstOrDefault(r => accessor.HttpContext?.User.IsInRole(r) == true) ?? "System";
    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public string? UserAgent => accessor.HttpContext?.Request.Headers.UserAgent.ToString();
    public string CorrelationId => accessor.HttpContext?.TraceIdentifier ?? Activity.Current?.TraceId.ToString() ?? _backgroundId;
    private readonly string _backgroundId = Guid.NewGuid().ToString("N");
}
