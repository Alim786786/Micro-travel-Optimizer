namespace Commute.Core.Planning;

/// <summary>Finds a good order for the stops: greedy to get one, then 2-opt to improve it.</summary>
internal static class RouteOptimizer
{
    public static Schedule Solve(Scheduler scheduler) => Improve(scheduler, Greedy(scheduler));

    /// <summary>Goes to the stop with the best score each time. Stops marked as final wait until the others are done.</summary>
    public static int[] Greedy(Scheduler scheduler)
    {
        var problem = scheduler.Problem;
        var order = new List<int>(problem.Stops.Count);
        var left = Enumerable.Range(0, problem.Stops.Count).Where(stop => stop != problem.StartStop).ToList();
        var schedule = scheduler.Start();

        while (left.Count > 0)
        {
            var onlyFinalLeft = left.TrueForAll(stop => problem.Stops[stop].IsFinal);
            var (best, bestScore) = (-1, double.PositiveInfinity);
            Schedule? bestSchedule = null;
            foreach (var stop in left)
            {
                if (problem.Stops[stop].IsFinal && !onlyFinalLeft)
                {
                    continue;
                }

                var next = scheduler.Visit(schedule, stop);
                var score = scheduler.Weights.Total(next, next.LegScore) - (next.Inversions * ScoreWeights.PriorityLevel)
                    + ((problem.Stops[stop].Priority - 1) * ScoreWeights.PriorityLevel);
                if (score < bestScore)
                {
                    (best, bestScore, bestSchedule) = (stop, score, next);
                }
            }

            order.Add(best);
            left.Remove(best);
            schedule = bestSchedule!;
        }

        return [.. order];
    }

    /// <summary>
    /// Reverses parts of the order for as long as that helps. A reversed part changes every time after it, so the
    /// schedule is played again from there.
    /// </summary>
    public static Schedule Improve(Scheduler scheduler, int[] order)
    {
        // Final stops can only change places with each other
        var firstFinal = Array.FindIndex(order, stop => scheduler.Problem.Stops[stop].IsFinal);
        firstFinal = firstFinal < 0 ? order.Length : firstFinal;

        // schedules[i] is the one after the first i stops
        var schedules = new Schedule[order.Length + 1];
        schedules[0] = scheduler.Start();
        for (var i = 0; i < order.Length; i++)
        {
            schedules[i + 1] = scheduler.Visit(schedules[i], order[i]);
        }

        bool improved;
        do
        {
            improved = false;
            for (var first = 0; first < order.Length; first++)
            {
                var end = first < firstFinal ? firstFinal : order.Length;
                for (var last = first + 1; last < end; last++)
                {
                    Array.Reverse(order, first, last - first + 1);
                    if (TryReplay(scheduler, order, schedules, first))
                    {
                        improved = true;
                    }
                    else
                    {
                        Array.Reverse(order, first, last - first + 1);
                    }
                }
            }
        }
        while (improved);

        return schedules[^1];
    }

    /// <summary>Keeps the new schedules, and returns true, only if the order is better than the one they were for.</summary>
    private static bool TryReplay(Scheduler scheduler, int[] order, Schedule[] schedules, int first)
    {
        // Rounding errors mustn't look like improvements, or this could go on forever
        var limit = scheduler.Score(schedules[^1]) - 1e-6;
        var replayed = new Schedule[order.Length - first];
        var schedule = schedules[first];
        for (var i = first; i < order.Length; i++)
        {
            schedule = scheduler.Visit(schedule, order[i]);
            if (scheduler.Score(schedule) >= limit)
            {
                return false;
            }

            replayed[i - first] = schedule;
        }

        replayed.CopyTo(schedules, first + 1);
        return true;
    }
}
