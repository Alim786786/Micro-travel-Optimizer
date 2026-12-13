namespace Commute.Core.Transit;

/// <summary>A ride from one position of a run's pattern to a later one.</summary>
internal readonly record struct Ride(int Run, int Trip, int BoardPosition, int AlightPosition);

/// <summary>
/// The arrays one search writes to. They take too long to allocate for every query, so the router reuses them.
/// Times are in seconds from the start of the query's date, per round and stop.
/// </summary>
internal sealed class Workspace(int stopCount, int maxRides)
{
    /// <summary>Later than any time. Half the range, so that adding a walk to it can't overflow.</summary>
    public const int Never = int.MaxValue / 2;

    private readonly int[] _rideTimes = new int[(maxRides + 1) * stopCount];
    private readonly Ride[] _rides = new Ride[(maxRides + 1) * stopCount];
    private readonly int[] _readyTimes = new int[(maxRides + 1) * stopCount];
    private readonly int[] _readyFrom = new int[(maxRides + 1) * stopCount];

    // The last round in which a stop was added to Ridden or Marked
    private readonly int[] _riddenRound = new int[stopCount];
    private readonly int[] _markedRound = new int[stopCount];

    private readonly List<int> _egressStops = [];
    private int[] _queuedPositions = [];

    /// <summary>Per stop, the walk from there to the destination, or <see cref="Never"/>.</summary>
    public int[] EgressSeconds { get; } = CreateFilled(stopCount);

    /// <summary>Per round, the stop where the best journey with that many rides ends, or -1 if it isn't an improvement.</summary>
    public int[] Targets { get; } = new int[maxRides + 1];

    /// <summary>Stops that became ready earlier in the last round, so the next round has to board there.</summary>
    public List<int> Marked { get; } = [];

    /// <summary>Stops that a ride reached earlier in this round.</summary>
    public List<int> Ridden { get; } = [];

    public List<int> QueuedRuns { get; } = [];

    public void Reset(int runCount)
    {
        RideTimes(0).Fill(Never);
        ReadyTimes(0).Fill(Never);
        Array.Fill(_riddenRound, -1);
        Array.Fill(_markedRound, -1);
        Array.Fill(Targets, -1);
        Marked.Clear();
        Ridden.Clear();

        foreach (var stop in _egressStops)
        {
            EgressSeconds[stop] = Never;
        }

        _egressStops.Clear();

        // Grows when a new timetable version or window has more runs
        if (_queuedPositions.Length < runCount)
        {
            _queuedPositions = CreateFilled(runCount);
        }
    }

    public void SetAccess(int stop, int ready)
    {
        ReadyTimes(0)[stop] = ready;
        Marked.Add(stop);
    }

    public void SetEgress(int stop, int seconds)
    {
        EgressSeconds[stop] = seconds;
        _egressStops.Add(stop);
    }

    /// <summary>When a ride first gets to each stop, with at most <paramref name="round"/> rides.</summary>
    public Span<int> RideTimes(int round) => _rideTimes.AsSpan(round * stopCount, stopCount);

    /// <summary>When one can first board at each stop after at most <paramref name="round"/> rides, including a walk to it.</summary>
    public Span<int> ReadyTimes(int round) => _readyTimes.AsSpan(round * stopCount, stopCount);

    /// <summary>The ride behind a ride time. Only valid for the round that set it.</summary>
    public Ride GetRide(int round, int stop) => _rides[(round * stopCount) + stop];

    /// <summary>
    /// The stop where the ride before ended: another one if there is a walk in between. Only valid for the round
    /// that set the ready time.
    /// </summary>
    public int ReadyFrom(int round, int stop) => _readyFrom[(round * stopCount) + stop];

    public void StartRound(int round)
    {
        RideTimes(round - 1).CopyTo(RideTimes(round));
        ReadyTimes(round - 1).CopyTo(ReadyTimes(round));
        Ridden.Clear();
        QueuedRuns.Clear();
    }

    public void Queue(int run, int position)
    {
        if (_queuedPositions[run] == Never)
        {
            QueuedRuns.Add(run);
        }

        _queuedPositions[run] = Math.Min(_queuedPositions[run], position);
    }

    public int TakeQueuedPosition(int run)
    {
        var position = _queuedPositions[run];
        _queuedPositions[run] = Never;
        return position;
    }

    public void SetRide(int round, int stop, int arrival, Ride ride)
    {
        var index = (round * stopCount) + stop;
        _rideTimes[index] = arrival;
        _rides[index] = ride;
        if (_riddenRound[stop] != round)
        {
            _riddenRound[stop] = round;
            Ridden.Add(stop);
        }
    }

    public void ImproveReady(int round, int stop, int ready, int from)
    {
        var index = (round * stopCount) + stop;
        if (ready >= _readyTimes[index])
        {
            return;
        }

        _readyTimes[index] = ready;
        _readyFrom[index] = from;
        if (_markedRound[stop] != round)
        {
            _markedRound[stop] = round;
            Marked.Add(stop);
        }
    }

    private static int[] CreateFilled(int length)
    {
        var array = new int[length];
        Array.Fill(array, Never);
        return array;
    }
}
