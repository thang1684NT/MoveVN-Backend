using System.Diagnostics;

public sealed class ProbeTimingHandler : DelegatingHandler
{
    public static readonly AsyncLocal<List<ProbeHttpTiming>?> Current = new();
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        int? status = null;
        try { var response = await base.SendAsync(request, ct); status = (int)response.StatusCode; return response; }
        finally
        {
            var timings = Current.Value;
            if (timings is not null) lock (timings) timings.Add(new(request.RequestUri!.AbsolutePath, watch.ElapsedMilliseconds, status));
        }
    }
}
public record ProbeHttpTiming(string Path, long Ms, int? Status);
