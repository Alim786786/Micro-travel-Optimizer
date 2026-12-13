using Commute.Core.Transit;

namespace Commute.Tests.Transit;

public sealed class ShapeCutterTests
{
    [Fact]
    public void Cuts_between_the_points_closest_to_the_stops()
    {
        // Stops are beside the road, not on it
        var result = Cut([(0, 0), (10, 0), (10, 10)], [(2, 1), (6, -1), (11, 5)], board: 1, alight: 2);

        Assert.Equal([(6, 0), (10, 0), (10, 5)], result);
    }

    [Fact]
    public void Follows_a_loop_the_right_way_around()
    {
        // A square that ends where it starts: the last stop is at the same corner as the first
        (double, double)[] square = [(0, 0), (10, 0), (10, 10), (0, 10), (0, 0)];
        (double, double)[] stops = [(0, 0), (10, 5), (5, 10), (0, 0)];

        Assert.Equal([(5, 10), (0, 10), (0, 0)], Cut(square, stops, board: 2, alight: 3));
        Assert.Equal([(0, 0), (10, 0), (10, 5)], Cut(square, stops, board: 0, alight: 1));
    }

    [Fact]
    public void Tells_the_way_there_from_the_way_back_on_the_same_street()
    {
        // Out and back, then on: a ride between two stops on the way back doesn't go to the far end
        (double, double)[] road = [(0, 0), (10, 0), (0, 0), (0, 10)];
        (double, double)[] stops = [(1, 0), (9, 0), (8, 0), (2, 0), (0, 9)];

        Assert.Equal([(1, 0), (9, 0)], Cut(road, stops, board: 0, alight: 1));
        Assert.Equal([(2, 0), (0, 0), (0, 9)], Cut(road, stops, board: 3, alight: 4));
        Assert.Equal([(8, 0), (2, 0)], Cut(road, stops, board: 2, alight: 3));
    }

    [Fact]
    public void Draws_from_stop_to_stop_without_a_shape() =>
        Assert.Equal([(1, 0), (5, 5), (9, 0)], Cut([], [(0, 0), (1, 0), (5, 5), (9, 0)], board: 1, alight: 3));

    /// <param name="shape">In steps of about 100 m from the equator, where degrees are the same in both directions.</param>
    private static List<(double X, double Y)> Cut((double X, double Y)[] shape, (double X, double Y)[] stops, int board, int alight) =>
        [.. ShapeCutter.Cut([.. shape.Select(ToPoint)], [.. stops.Select(ToPoint)], board, alight)
            .Select(point => (Math.Round(point.Lon * 1000, 3), Math.Round(point.Lat * 1000, 3)))];

    private static GeoPoint ToPoint((double X, double Y) point) => new(point.Y / 1000, point.X / 1000);
}
