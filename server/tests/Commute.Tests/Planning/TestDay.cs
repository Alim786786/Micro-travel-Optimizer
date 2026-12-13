using System.Globalization;
using Commute.Core.Contracts;
using Commute.Core.Planning;
using Commute.Tests.Transit;

namespace Commute.Tests.Planning;

/// <summary>A day to plan with made-up travel times. Point 0 is the origin, and stop i is at point i + 1.</summary>
internal sealed class TestDay
{
    public static readonly PlanClock Clock = new(new DateOnly(2026, 12, 16), TestNetwork.Toronto);

    private readonly List<ProblemStop> _stops = [];
    private readonly Dictionary<(TravelMode Mode, int From, int To), int> _minutes = [];

    public int Start { get; init; } = At("09:00");
    public int? Deadline { get; init; }
    public int? StartStop { get; init; }
    public DriveWith DriveWith { get; init; }

    /// <summary>Free parking and petrol, so that tests of the times don't depend on prices.</summary>
    public PlannerOptions Options { get; init; } = new() { ParkingPerHour = 0, CarCostPerKm = 0, TransitFare = 0 };

    public static int At(string time) => Clock.ToMinute(TimeOnly.Parse(time, CultureInfo.InvariantCulture));

    public TestDay Stop(
        int service = 10, int priority = 1, bool isFinal = false, TravelMode? by = null, string? open = null, string? close = null, int? point = null)
    {
        _stops.Add(new ProblemStop(
            point ?? _stops.Count + 1, service, priority, isFinal, by, open is null ? 0 : At(open), close is null ? int.MaxValue : At(close)));
        return this;
    }

    /// <summary>The same time in both directions.</summary>
    public TestDay Travel(int a, int b, int? drive = null, int? walk = null, int? transit = null)
    {
        Add(TravelMode.Drive, drive);
        Add(TravelMode.Walk, walk);
        Add(TravelMode.Transit, transit);
        return this;

        void Add(TravelMode mode, int? minutes)
        {
            if (minutes is { } value)
            {
                _minutes[(mode, a, b)] = _minutes[(mode, b, a)] = value;
            }
        }
    }

    public RouteProblem Problem => new(
        _stops, StartStop is { } stop ? _stops[stop].Point : 0, Start, StartStop, Deadline, DriveWith);

    public PreparedTravelTimes Times => new(
        new FixedTimes(TravelMode.Transit, _minutes), new FixedTimes(TravelMode.Walk, _minutes), new FixedTimes(TravelMode.Drive, _minutes));

    public Scheduler CreateScheduler(ModeSet? modes = null, ScoreWeights? weights = null) =>
        new(Problem, Times, modes ?? new ModeSet(true, true, true), weights ?? new ScoreWeights(), Clock, Options);

    public Schedule Solve(ModeSet? modes = null) => RouteOptimizer.Solve(CreateScheduler(modes));

    public SearchResult Search(bool minimizeTransfers = false, bool minimizeCost = false, params TravelMode[] modes) => PlanSearch.Run(
        Problem, Times, new SearchPreferences(modes, minimizeTransfers, minimizeCost), Clock, Options);

    /// <summary>For example "walk 09:00-09:10 to 0, drive 09:20-09:25 to 1".</summary>
    public static string Describe(Schedule schedule) => string.Join(", ", schedule.Legs.Select(visit =>
        $"{visit.Option!.Mode.ToString().ToLowerInvariant()} {Clock.Format(visit.Leave)}-{Clock.Format(visit.Arrive)} to {visit.Stop}"));

    private sealed class FixedTimes(TravelMode mode, Dictionary<(TravelMode Mode, int From, int To), int> minutes) : ITravelTimes
    {
        public IReadOnlyList<TravelOption> Find(int from, int to, DateTimeOffset departAt) =>
            from == to ? (mode == TravelMode.Walk ? [new TravelOption(mode, departAt, departAt, 0, false)] : [])
            : minutes.TryGetValue((mode, from, to), out var value) ? [new TravelOption(mode, departAt, departAt.AddMinutes(value), value * 500, false)]
            : [];
    }
}
