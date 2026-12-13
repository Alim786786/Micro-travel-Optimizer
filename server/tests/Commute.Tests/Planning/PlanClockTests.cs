using Commute.Core.Planning;
using Commute.Tests.Transit;

namespace Commute.Tests.Planning;

public sealed class PlanClockTests
{
    [Fact]
    public void Midnight_is_never_written_as_24()
    {
        var clock = TestDay.Clock;

        Assert.Equal("00:10", clock.Format((24 * 60) + 10));
        Assert.Equal((24 * 60) + 10, clock.ToMinute(new TimeOnly(0, 10), daysLater: 1));
    }

    [Fact]
    public void Leaving_is_rounded_down_and_arriving_up()
    {
        var time = TestDay.Clock.ToTime(600).AddSeconds(20);

        Assert.Equal((600, 601), (TestDay.Clock.Floor(time), TestDay.Clock.Ceiling(time)));
        Assert.Equal((600, 600), (TestDay.Clock.Floor(TestDay.Clock.ToTime(600)), TestDay.Clock.Ceiling(TestDay.Clock.ToTime(600))));
    }

    [Theory]
    [InlineData("2026-11-01", 25)]
    [InlineData("2027-03-14", 23)]
    public void Days_on_which_the_clocks_change_are_longer_or_shorter(string date, int hours)
    {
        var clock = new PlanClock(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), TestNetwork.Toronto);

        Assert.Equal(hours * 60, clock.ToMinute(TimeOnly.MinValue, daysLater: 1));
        Assert.Equal("09:00", clock.Format(clock.ToMinute(new TimeOnly(9, 0))));
    }
}
