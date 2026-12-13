using Commute.Core.Contracts;

namespace Commute.Core.Planning;

/// <param name="Modes">The allowed modes, the preferred one first.</param>
internal sealed record SearchPreferences(IReadOnlyList<TravelMode> Modes, bool MinimizeTransfers, bool MinimizeCost);

/// <param name="Faster">Null when nothing worth mentioning was found, like <paramref name="Cheaper"/>.</param>
internal sealed record SearchResult(Schedule Best, Schedule? Faster, Schedule? Cheaper);

/// <summary>
/// Solves the problem with the user's weights, with weights that only care about time, and with weights that mostly
/// care about money. The plan and its alternatives are then picked from everything that was found.
/// </summary>
internal static class PlanSearch
{
    /// <summary>For each place a mode has lower down the list of preferences.</summary>
    private const double PenaltyPerRank = 20;

    private const int WorthwhileMinutes = 3;
    private const double WorthwhileDollars = 0.5;
    private const int MaxWalkToSaveMoney = 30;

    public static SearchResult Run(
        RouteProblem problem, PreparedTravelTimes times, SearchPreferences preferences, PlanClock clock, PlannerOptions options)
    {
        var weights = CreateWeights(preferences);
        ScoreWeights[] objectives =
        [
            weights,
            new() { MinutesPerDollar = 0, PerTransfer = 1, PerMinuteOverTolerance = 0 },
            new() { MinutesPerDollar = 60, PerTransfer = 2, MaxWalkMinutes = MaxWalkToSaveMoney },
        ];

        var modeSets = CreateModeSets(problem.DriveWith, preferences.Modes);
        var found = (
            from objective in objectives
            from modes in modeSets
            select RouteOptimizer.Solve(new Scheduler(problem, times, modes, objective, clock, options))).ToList();

        var best = found.MinBy(weights.Total)!;

        // An alternative may not make anyone late, or leave a stop out, when the plan doesn't
        var alternatives = found.Where(schedule => schedule.SkippedCount <= best.SkippedCount
            && schedule.LateMinutes <= best.LateMinutes
            && schedule.DeadlineLateMinutes <= best.DeadlineLateMinutes).ToList();

        return new SearchResult(
            best,
            alternatives
                .Where(schedule => schedule.TravelMinutes <= best.TravelMinutes - WorthwhileMinutes && schedule.End <= best.End)
                .OrderBy(schedule => schedule.TravelMinutes)
                .ThenBy(schedule => schedule.Cost)
                .FirstOrDefault(),
            alternatives
                .Where(schedule => schedule.Cost <= best.Cost - WorthwhileDollars && schedule.LongestWalk <= MaxWalkToSaveMoney)
                .OrderBy(schedule => Math.Round(schedule.Cost, 2))
                .ThenBy(schedule => schedule.End)
                .FirstOrDefault());
    }

    private static ScoreWeights CreateWeights(SearchPreferences preferences)
    {
        // Walking itself has no penalty for its place: a short walk suits everyone, and a long one is already penalized
        var ranked = preferences.Modes.Where((mode, index) => mode != TravelMode.Walk || index == 0).ToList();
        return new ScoreWeights
        {
            MinutesPerDollar = preferences.MinimizeCost ? 8 : 2,
            PerTransfer = preferences.MinimizeTransfers ? 15 : 5,
            TransitPenalty = Math.Max(0, ranked.IndexOf(TravelMode.Transit)) * PenaltyPerRank,
            DrivePenalty = Math.Max(0, ranked.IndexOf(TravelMode.Drive)) * PenaltyPerRank,
        };
    }

    private static List<ModeSet> CreateModeSets(DriveWith driveWith, IReadOnlyList<TravelMode> modes)
    {
        var all = new ModeSet(modes.Contains(TravelMode.Transit), modes.Contains(TravelMode.Walk), modes.Contains(TravelMode.Drive));

        // Your own car comes along for the whole day or stays at home. Any leg can use a ride service, but these two
        // are still worth trying: choosing leg by leg doesn't see that a transit fare also pays for the next leg.
        List<ModeSet> sets = [all with { Drive = false }, new ModeSet(Transit: false, Walk: false, all.Drive)];
        if (driveWith == DriveWith.RideService)
        {
            sets.Add(all);
        }

        return [.. sets.Where(set => !set.IsEmpty).Distinct()];
    }
}
