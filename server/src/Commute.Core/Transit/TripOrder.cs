namespace Commute.Core.Transit;

/// <summary>
/// Keeps trips in an order where no trip overtakes an earlier one. The router relies on it: boarding the first
/// trip that leaves is then always best, and that trip can be found with a binary search.
/// </summary>
internal static class TripOrder
{
    /// <summary>Whether the trips are already in order at every stop.</summary>
    public static bool IsFifo<TTimes>(ReadOnlySpan<int> trips, int[] tripFirstStopTime, int stopCount, TTimes times, int day)
        where TTimes : struct, ITripTimes
    {
        for (var i = 1; i < trips.Length; i++)
        {
            if (!Follows(tripFirstStopTime[trips[i - 1]], tripFirstStopTime[trips[i]], stopCount, times, day))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Divides trips with the same stops into as few groups as a first-fit needs, each in order at every stop.
    /// Almost always that is one group with all of them.
    /// </summary>
    public static List<int[]> Split<TTimes>(ReadOnlySpan<int> trips, int[] tripFirstStopTime, int stopCount, TTimes times, int day)
        where TTimes : struct, ITripTimes
    {
        var sorted = trips.ToArray();
        Array.Sort(sorted, (a, b) =>
        {
            var (firstA, firstB) = (tripFirstStopTime[a], tripFirstStopTime[b]);
            var order = times.Departure(firstA, day).CompareTo(times.Departure(firstB, day));
            if (order == 0)
            {
                order = times.Arrival(firstA + stopCount - 1, day).CompareTo(times.Arrival(firstB + stopCount - 1, day));
            }

            return order != 0 ? order : a.CompareTo(b);
        });

        var groups = new List<List<int>>();
        foreach (var trip in sorted)
        {
            var group = groups.Find(g => Follows(tripFirstStopTime[g[^1]], tripFirstStopTime[trip], stopCount, times, day));
            if (group is null)
            {
                groups.Add(group = []);
            }

            group.Add(trip);
        }

        return groups.ConvertAll(group => group.ToArray());
    }

    private static bool Follows<TTimes>(int earlier, int later, int stopCount, TTimes times, int day)
        where TTimes : struct, ITripTimes
    {
        for (var position = 0; position < stopCount; position++)
        {
            if (times.Arrival(later + position, day) < times.Arrival(earlier + position, day)
                || times.Departure(later + position, day) < times.Departure(earlier + position, day))
            {
                return false;
            }
        }

        return true;
    }
}
