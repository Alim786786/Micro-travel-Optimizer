namespace Commute.Core.Transit.Live;

/// <summary>
/// One moment's delays, ready for the router. It takes a while to make, so make one for each new snapshot of the
/// feeds and share it between requests.
/// </summary>
public sealed class LiveTimetable
{
    private readonly Dictionary<DateOnly, LiveDay> _days;

    private LiveTimetable(Dictionary<DateOnly, LiveDay> days, IReadOnlySet<LiveFeed> feeds) => (_days, Feeds) = (days, feeds);

    /// <summary>The feeds that the delays came from. One that is missing was unavailable or outdated.</summary>
    public IReadOnlySet<LiveFeed> Feeds { get; }

    /// <param name="router">The only router that it can be used with.</param>
    /// <param name="today">Searches for this date and the next use the delays. Predictions don't reach any further.</param>
    public static LiveTimetable Create(
        RaptorRouter router, IReadOnlyCollection<TripDelay> trips, IReadOnlySet<LiveFeed> feeds, DateOnly today)
    {
        var days = new Dictionary<DateOnly, LiveDay>();
        foreach (var date in new[] { today, today.AddDays(1) })
        {
            var window = router.GetWindow(date);
            var times = new LiveTimes(router.Timetable, window, date, trips);
            days.Add(date, new LiveDay(window.WithTimes(times), times));
        }

        return new LiveTimetable(days, feeds);
    }

    /// <summary>Null for a date too far away to have live data.</summary>
    internal LiveDay? GetDay(DateOnly date) => _days.TryGetValue(date, out var day) ? day : null;

    internal readonly record struct LiveDay(ServiceWindow Window, LiveTimes Times);
}
