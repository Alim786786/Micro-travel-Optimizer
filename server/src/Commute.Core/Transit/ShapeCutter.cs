namespace Commute.Core.Transit;

/// <summary>Cuts the part of a trip's line on the map that belongs to one ride.</summary>
public static class ShapeCutter
{
    /// <param name="shape">The line of the whole trip.</param>
    /// <param name="stops">Every stop of the trip, in order.</param>
    /// <returns>The line from the one stop to the other, which starts and ends at the points closest to them.</returns>
    /// <remarks>
    /// The point of the line closest to a stop isn't enough: a line can pass the same corner twice, on a loop or on
    /// the way back. So all stops are matched together, each no earlier on the line than the one before, with the
    /// smallest possible sum of squared distances.
    /// </remarks>
    public static IReadOnlyList<GeoPoint> Cut(IReadOnlyList<GeoPoint> shape, IReadOnlyList<GeoPoint> stops, int board, int alight)
    {
        var stopToStop = stops.Skip(board).Take(alight - board + 1);
        if (shape.Count < 2)
        {
            return [.. stopToStop];
        }

        var segments = shape.Count - 1;
        var shares = new double[stops.Count, segments];

        // For the last stop so far on each segment: the lowest cost up to there, and the segment of the stop before it
        var costs = new double[segments];
        var previousSegments = new int[stops.Count, segments];
        for (var stop = 0; stop < stops.Count; stop++)
        {
            var (lowest, lowestSegment) = (stop == 0 ? 0 : double.PositiveInfinity, 0);
            for (var segment = 0; segment < segments; segment++)
            {
                (shares[stop, segment], var cost) = Project(shape[segment], shape[segment + 1], stops[stop]);

                // costs still has the stop before. It can be on the same segment too, if it isn't further along
                var same = stop > 0 && shares[stop - 1, segment] <= shares[stop, segment] ? costs[segment] : double.PositiveInfinity;
                var next = same < lowest ? (Cost: same, Segment: segment) : (Cost: lowest, Segment: lowestSegment);
                previousSegments[stop, segment] = next.Segment;
                if (stop > 0 && costs[segment] < lowest)
                {
                    (lowest, lowestSegment) = (costs[segment], segment);
                }

                costs[segment] = next.Cost + cost;
            }
        }

        var last = Array.IndexOf(costs, costs.Min());
        if (double.IsInfinity(costs[last]))
        {
            return [.. stopToStop];
        }

        var end = last;
        for (var stop = stops.Count - 1; stop > board; stop--)
        {
            end = stop == alight ? last : end;
            last = previousSegments[stop, last];
        }

        List<GeoPoint> result = [PointAt(shape, last, shares[board, last])];
        for (var point = last + 1; point <= end; point++)
        {
            result.Add(shape[point]);
        }

        result.Add(PointAt(shape, end, shares[alight, end]));
        return result;
    }

    /// <summary>How far along the segment the closest point to the stop is, from 0 to 1, and its squared distance.</summary>
    private static (double Share, double Cost) Project(GeoPoint from, GeoPoint to, GeoPoint stop)
    {
        // Degrees of longitude are shorter than degrees of latitude. Within a city, that is the only correction needed
        var scale = Math.Cos(double.DegreesToRadians(stop.Lat));
        var (dx, dy) = ((to.Lon - from.Lon) * scale, to.Lat - from.Lat);
        var (px, py) = ((stop.Lon - from.Lon) * scale, stop.Lat - from.Lat);
        var length = (dx * dx) + (dy * dy);
        var share = length == 0 ? 0 : Math.Clamp(((px * dx) + (py * dy)) / length, 0, 1);
        var (ex, ey) = (px - (share * dx), py - (share * dy));
        return (share, (ex * ex) + (ey * ey));
    }

    private static GeoPoint PointAt(IReadOnlyList<GeoPoint> shape, int segment, double share)
    {
        var (from, to) = (shape[segment], shape[segment + 1]);
        return new GeoPoint(from.Lat + ((to.Lat - from.Lat) * share), from.Lon + ((to.Lon - from.Lon) * share));
    }
}
