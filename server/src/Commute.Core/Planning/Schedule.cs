using Commute.Core.Contracts;

namespace Commute.Core.Planning;

/// <summary>Getting to a stop and spending time there.</summary>
/// <param name="Stop">Null for the origin.</param>
/// <param name="Option">How to get there; null where the day starts.</param>
/// <param name="Ready">When the stop before was finished.</param>
/// <param name="Leave">Later than <paramref name="Ready"/> when there is a wait for the first ride.</param>
/// <param name="Start">When the service starts.</param>
internal sealed record Visit(
    int? Stop, int Point, TravelOption? Option, int Ready, int Leave, int Arrive, int Start, int End, int LateMinutes, double Cost)
{
    public int EarlyMinutes => Start - Arrive;
}

/// <summary>
/// The visits so far. Immutable and linked to what came before, so that many schedules can share their first part.
/// </summary>
/// <param name="FareUntil">Until when the last transit fare that was paid is valid.</param>
/// <param name="LegScore">The sum of the legs' scores, with the weights the schedule was made for.</param>
/// <param name="Inversions">How many levels of priority were skipped, over every pair of stops in the wrong order.</param>
internal sealed record Schedule(
    Schedule? Previous,
    Visit? Last,
    int Point,
    int Minute,
    int? Deadline,
    DateTimeOffset? FareUntil = null,
    double LegScore = 0,
    int Inversions = 0,
    int SkippedCount = 0,
    int? SkippedStop = null)
{
    /// <summary>When everything is done.</summary>
    public int End => Minute;

    public int DeadlineLateMinutes => Math.Max(0, End - (Deadline ?? int.MaxValue));

    public IEnumerable<Visit> Visits => History().Select(schedule => schedule.Last).OfType<Visit>();

    public IEnumerable<Visit> Legs => Visits.Where(visit => visit.Option is not null);

    /// <summary>The stops there is no way to get to.</summary>
    public IEnumerable<int> Skipped => History().Select(schedule => schedule.SkippedStop).OfType<int>();

    public int TravelMinutes => Legs.Sum(visit => visit.Arrive - visit.Leave);
    public double Cost => Legs.Sum(visit => visit.Cost);
    public int LateMinutes => Visits.Sum(visit => visit.LateMinutes);

    public int LongestWalk => Legs
        .Where(visit => visit.Option!.Mode == TravelMode.Walk)
        .Select(visit => visit.Arrive - visit.Leave)
        .DefaultIfEmpty()
        .Max();

    private IEnumerable<Schedule> History()
    {
        var history = new Stack<Schedule>();
        for (var schedule = this; schedule is not null; schedule = schedule.Previous)
        {
            history.Push(schedule);
        }

        return history;
    }
}
