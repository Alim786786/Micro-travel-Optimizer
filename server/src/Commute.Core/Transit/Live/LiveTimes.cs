namespace Commute.Core.Transit.Live;

/// <summary>
/// The timetable plus live delays. At most a few thousand of the 100,000 trips have one, so delays are kept in pages
/// of 64 stop times, and all pages without any delay are the same one. Looking one up takes no branches.
/// </summary>
internal readonly struct LiveTimes : ITripTimes
{
    private const int PageBits = 6;
    private const int PageSize = 1 << PageBits;

    private readonly int[] _arrivals;
    private readonly int[] _departures;
    private readonly int[] _dayOffsets;

    /// <summary>Per service day, where each page of stop times starts in the arrays below. 0 is the page without delays.</summary>
    private readonly int[][] _pages;
    private readonly int[] _delays;
    private readonly bool[] _isLive;
    private readonly HashSet<(int Trip, int Day)> _cancelled = [];

    /// <param name="window">Delays on other service dates than the ones in this window are left out.</param>
    /// <param name="date">The date that the window is for.</param>
    public LiveTimes(Timetable timetable, ServiceWindow window, DateOnly date, IEnumerable<TripDelay> trips)
    {
        (_arrivals, _departures, _dayOffsets) = (timetable.Arrivals, timetable.Departures, window.DayOffsets);
        _pages = [.. window.DayOffsets.Select(_ => new int[(timetable.StopTimeCount >> PageBits) + 1])];
        var delays = new List<int>(new int[PageSize]);
        var isLive = new List<bool>(new bool[PageSize]);

        foreach (var delay in trips)
        {
            var day = Array.IndexOf(window.DayDeltas, delay.ServiceDate.DayNumber - date.DayNumber);
            if (day < 0 || !timetable.TripIndexes.TryGetValue(delay.TripId, out var trip))
            {
                continue;
            }

            if (delay.IsCancelled)
            {
                _cancelled.Add((trip, day));
                continue;
            }

            if (delay.Delays.Length != timetable.Patterns[timetable.TripPatterns[trip]].StopCount)
            {
                throw new ArgumentException($"The delays of trip {delay.TripId} are for another timetable.", nameof(trips));
            }

            for (var position = 0; position < delay.Delays.Length; position++)
            {
                var stopTime = timetable.TripFirstStopTime[trip] + position;
                ref var page = ref _pages[day][stopTime >> PageBits];
                if (page == 0)
                {
                    page = delays.Count;
                    delays.AddRange(new int[PageSize]);
                    isLive.AddRange(new bool[PageSize]);
                }

                delays[page + (stopTime & (PageSize - 1))] = delay.Delays[position];
                isLive[page + (stopTime & (PageSize - 1))] = delay.IsLive[position];
            }
        }

        (_delays, _isLive) = ([.. delays], [.. isLive]);
    }

    public int Arrival(int stopTime, int day) => _arrivals[stopTime] + _dayOffsets[day] + _delays[IndexOf(stopTime, day)];

    public int Departure(int stopTime, int day) => _departures[stopTime] + _dayOffsets[day] + _delays[IndexOf(stopTime, day)];

    public bool IsLive(int stopTime, int day) => _isLive[IndexOf(stopTime, day)];

    public bool IsCancelled(int trip, int day) => _cancelled.Contains((trip, day));

    private int IndexOf(int stopTime, int day) => _pages[day][stopTime >> PageBits] + (stopTime & (PageSize - 1));
}
