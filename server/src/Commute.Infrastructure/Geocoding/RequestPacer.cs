namespace Commute.Infrastructure.Geocoding;

/// <summary>Keeps a minimum time between the starts of any two requests, whoever sends them.</summary>
internal sealed class RequestPacer(TimeProvider timeProvider, TimeSpan interval) : IDisposable
{
    private readonly SemaphoreSlim _turn = new(1);
    private long? _lastStart;

    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken);
        try
        {
            // Timers can fire a little early
            while (_lastStart is { } lastStart && interval - timeProvider.GetElapsedTime(lastStart) is { Ticks: > 0 } wait)
            {
                await Task.Delay(wait + TimeSpan.FromMilliseconds(1), timeProvider, cancellationToken);
            }

            _lastStart = timeProvider.GetTimestamp();
        }
        finally
        {
            _turn.Release();
        }
    }

    public void Dispose() => _turn.Dispose();
}

/// <summary>Must be the innermost handler: outside the one that retries, it would let the retries through unpaced.</summary>
internal sealed class PacingHandler(RequestPacer pacer) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await pacer.WaitAsync(cancellationToken);
        return await base.SendAsync(request, cancellationToken);
    }
}
