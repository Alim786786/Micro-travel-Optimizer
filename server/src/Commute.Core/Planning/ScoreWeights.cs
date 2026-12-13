using Commute.Core.Contracts;

namespace Commute.Core.Planning;

/// <summary>What makes one schedule better than another. Everything is expressed in minutes; lower is better.</summary>
internal sealed record ScoreWeights
{
    private const double EarlyPerMinute = 0.5;
    private const double LatePerMinute = 30;
    private const double SkippedStop = 1_000_000;

    /// <summary>For visiting a stop before one that is a level more important.</summary>
    public const double PriorityLevel = 10;

    /// <summary>How many minutes it is worth to save a dollar.</summary>
    public double MinutesPerDollar { get; init; } = 2;

    public double PerTransfer { get; init; } = 5;

    /// <summary>For each leg by transit, and by car.</summary>
    public double TransitPenalty { get; init; }
    public double DrivePenalty { get; init; }

    /// <summary>Walks up to this long are as good as any other way to travel.</summary>
    public double WalkToleranceMinutes { get; init; } = 15;
    public double PerMinuteOverTolerance { get; init; } = 2;

    /// <summary>Longer walks aren't considered at all.</summary>
    public int MaxWalkMinutes { get; init; } = int.MaxValue;

    public double Leg(Visit visit)
    {
        var score = visit.Arrive - visit.Ready
            + (visit.EarlyMinutes * EarlyPerMinute)
            + (visit.LateMinutes * LatePerMinute)
            + (visit.Cost * MinutesPerDollar);

        return score + visit.Option!.Mode switch
        {
            TravelMode.Transit => TransitPenalty + (visit.Option.Transfers * PerTransfer),
            TravelMode.Drive => DrivePenalty,
            _ => Math.Max(0, visit.Arrive - visit.Leave - WalkToleranceMinutes) * PerMinuteOverTolerance,
        };
    }

    /// <param name="legs">The sum of <see cref="Leg"/> over the visits.</param>
    public double Total(Schedule schedule, double legs) =>
        legs + (schedule.Inversions * PriorityLevel) + (schedule.DeadlineLateMinutes * LatePerMinute) + (schedule.SkippedCount * SkippedStop);

    public double Total(Schedule schedule) => Total(schedule, schedule.Visits.Where(visit => visit.Option is not null).Sum(Leg));
}
