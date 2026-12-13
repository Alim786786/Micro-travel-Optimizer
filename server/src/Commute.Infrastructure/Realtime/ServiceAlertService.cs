using Commute.Core.Transit;
using Commute.Core.Transit.Live;
using Commute.Infrastructure.Transit;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Commute.Infrastructure.Realtime;

/// <param name="Count">The number of alerts that can affect a ride, now or later.</param>
public sealed record AlertStatus(DateTimeOffset Timestamp, TimeSpan Age, bool IsInUse, int Count);

/// <summary>Keeps the alerts of the loaded timetable current, and drops them when the worker has stopped reading them.</summary>
public sealed class ServiceAlertService(
    AlertStore store,
    TimetableProvider timetables,
    IOptions<RealtimeOptions> options,
    TimeProvider timeProvider,
    ILogger<ServiceAlertService> logger) : BackgroundService
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);

    private volatile AlertSnapshot? _snapshot;
    private bool _canRead = true;

    // What the alerts in use were made of
    private AlertIndex? _index;
    private IReadOnlyList<ServiceAlert>? _indexed;
    private RaptorRouter? _router;

    /// <summary>Null when there have never been any alerts.</summary>
    public AlertStatus? GetStatus() => _snapshot is { } snapshot
        ? new AlertStatus(
            snapshot.Timestamp, timeProvider.GetUtcNow() - snapshot.Timestamp, timetables.Current?.Alerts is not null, snapshot.Alerts.Count)
        : null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.RefreshInterval, timeProvider);
        do
        {
            await ReadAsync(stoppingToken);
            try
            {
                Refresh();
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Could not apply the service alerts, so plans don't mention any");
                _snapshot = null;
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ReadTimeout);
        try
        {
            if (await store.ReadAsync(_snapshot?.Timestamp, timeout.Token) is { } snapshot)
            {
                _snapshot = snapshot;
            }

            _canRead = true;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            if (_canRead)
            {
                logger.LogWarning("Could not read service alerts, and will keep trying: {Error}", exception.Message);
            }

            _canRead = false;
        }
    }

    private void Refresh()
    {
        if (timetables.Current is not { } loaded)
        {
            return;
        }

        var snapshot = _snapshot;
        var isUsable = snapshot is not null && timeProvider.GetUtcNow() - snapshot.Timestamp <= options.Value.AlertsMaxAge;
        if (isUsable && !(ReferenceEquals(_router, loaded.Router) && ReferenceEquals(_indexed, snapshot!.Alerts)))
        {
            (_index, _indexed, _router) = (new AlertIndex(loaded.Router.Timetable, snapshot!.Alerts), snapshot.Alerts, loaded.Router);
        }

        var alerts = isUsable ? _index : null;
        if (ReferenceEquals(loaded.Alerts, alerts))
        {
            return;
        }

        // Fails if something else changed in the meantime. The next refresh then tries again
        if (timetables.TryUpdate(loaded, loaded with { Alerts = alerts }) && (loaded.Alerts is null) != (alerts is null))
        {
            logger.LogInformation("Plans now {Use} the TTC's service alerts", alerts is null ? "don't know" : "know");
        }
    }
}
