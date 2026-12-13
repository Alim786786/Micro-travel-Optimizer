using Commute.Core;
using Commute.Core.Gtfs;

namespace Commute.Tests;

public sealed class CoreTests
{
    [Theory]
    [InlineData("00:00:00", 0)]
    [InlineData("8:05:09", 29109)]
    [InlineData("08:05:09", 29109)]
    [InlineData("24:00:00", 86400)]
    [InlineData("31:01:49", 111709)]
    public void Gtfs_times_count_seconds_past_midnight(string text, int expected)
    {
        Assert.True(GtfsTime.TryParseSeconds(text, out var seconds));
        Assert.Equal(expected, seconds);
    }

    [Theory]
    [InlineData("")]
    [InlineData("08:05")]
    [InlineData("08:60:00")]
    [InlineData("08:00:60")]
    [InlineData("-8:00:00")]
    [InlineData("08:00:00Z")]
    [InlineData("eight")]
    public void Malformed_gtfs_times_are_rejected(string text) => Assert.False(GtfsTime.TryParseSeconds(text, out _));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(135, 130)]
    [InlineData(400, 386)]
    public void Walking_time_includes_the_detour_factor(double meters, int expected) =>
        Assert.Equal(expected, Walking.EstimateSeconds(meters));
}
