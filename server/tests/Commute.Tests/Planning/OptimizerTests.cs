using Commute.Core.Contracts;
using Commute.Core.Planning;

namespace Commute.Tests.Planning;

public sealed class OptimizerTests
{
    /// <summary>The network of the old TypeScript tests.</summary>
    private static TestDay TwoStops(string? firstOpen = null, string? firstClose = null, string? secondOpen = null, string? secondClose = null) =>
        new TestDay { Deadline = TestDay.At("17:00") }
            .Stop(service: 15, priority: 1, open: firstOpen, close: firstClose)
            .Stop(service: 10, priority: 2, open: secondOpen, close: secondClose)
            .Travel(0, 1, drive: 5, walk: 15, transit: 8)
            .Travel(0, 2, drive: 8, walk: 20, transit: 12)
            .Travel(1, 2, drive: 6, walk: 18, transit: 10);

    [Fact]
    public void Visits_every_stop_from_the_origin() =>
        Assert.Equal("drive 09:00-09:05 to 0, drive 09:20-09:26 to 1", TestDay.Describe(TwoStops().Solve()));

    [Fact]
    public void Arrives_within_time_windows()
    {
        var schedule = TwoStops("09:30", "09:45", "10:00", "10:15").Solve();

        Assert.Equal("drive 09:00-09:05 to 0, drive 09:45-09:51 to 1", TestDay.Describe(schedule));
        Assert.Equal(0, schedule.LateMinutes);
    }

    [Fact]
    public void Waits_for_a_window_to_open_before_the_service_starts()
    {
        var schedule = new TestDay().Stop(service: 10, open: "10:00", close: "10:15").Stop(service: 0, isFinal: true)
            .Travel(0, 1, walk: 5).Travel(1, 2, walk: 4).Solve();

        Assert.Equal("walk 09:00-09:05 to 0, walk 10:10-10:14 to 1", TestDay.Describe(schedule));
    }

    [Fact]
    public void Visits_the_final_stop_last_even_when_it_is_closest()
    {
        var schedule = new TestDay().Stop(service: 0, isFinal: true).Stop().Stop()
            .Travel(0, 1, walk: 1).Travel(0, 2, walk: 5).Travel(0, 3, walk: 20)
            .Travel(1, 2, walk: 5).Travel(1, 3, walk: 20).Travel(2, 3, walk: 18).Solve();

        Assert.Equal([1, 2, 0], schedule.Legs.Select(visit => visit.Stop!.Value));
    }

    [Fact]
    public void Counts_the_minutes_after_the_deadline()
    {
        var schedule = new TestDay { Deadline = TestDay.At("09:05") }.Stop(service: 10).Travel(0, 1, drive: 12).Solve();

        Assert.Equal(17, schedule.DeadlineLateMinutes);
    }

    [Fact]
    public void Two_opt_untangles_the_greedy_order_and_plays_the_times_again()
    {
        // On a line at -11, -1, 2 and 25: going to the nearest stop each time means going back and forth
        var day = Line(-11, -1, 2, 25);
        var scheduler = day.CreateScheduler();
        var greedy = RouteOptimizer.Greedy(scheduler);

        var schedule = RouteOptimizer.Improve(scheduler, [.. greedy]);

        Assert.Equal([1, 2, 0, 3], greedy);
        Assert.Equal([0, 1, 2, 3], schedule.Legs.Select(visit => visit.Stop!.Value));
        Assert.Equal("walk 09:00-09:11 to 0, walk 09:21-09:31 to 1, walk 09:41-09:44 to 2, walk 09:54-10:17 to 3", TestDay.Describe(schedule));
    }

    [Fact]
    public void Two_opt_moves_a_stop_forward_to_meet_its_window()
    {
        // The nearest stop first would make the other one late
        var schedule = new TestDay().Stop(service: 30).Stop(service: 5, close: "09:20")
            .Travel(0, 1, walk: 5).Travel(0, 2, walk: 10).Travel(1, 2, walk: 10).Solve();

        Assert.Equal([1, 0], schedule.Legs.Select(visit => visit.Stop!.Value));
        Assert.Equal(0, schedule.LateMinutes);
    }

    [Fact]
    public void Visits_two_stops_at_the_same_place()
    {
        var schedule = new TestDay().Stop(point: 1).Stop(point: 1).Travel(0, 1, walk: 5).Solve();

        Assert.Equal("walk 09:00-09:05 to 0, walk 09:15-09:15 to 1", TestDay.Describe(schedule));
    }

    [Fact]
    public void Starts_at_a_stop_without_visiting_it_again()
    {
        var schedule = new TestDay { StartStop = 1, Start = TestDay.At("10:00") }
            .Stop(service: 5).Stop(service: 20).Travel(1, 2, walk: 7).Solve();

        Assert.Equal("walk 10:20-10:27 to 0", TestDay.Describe(schedule));
    }

    [Fact]
    public void Goes_to_an_important_stop_first_unless_that_is_a_long_detour()
    {
        TestDay Day(int detour) => new TestDay().Stop(priority: 3).Stop(priority: 1)
            .Travel(0, 1, walk: 1).Travel(0, 2, walk: detour).Travel(1, 2, walk: detour);

        Assert.Equal([1, 0], Day(10).Solve().Legs.Select(visit => visit.Stop!.Value));
        Assert.Equal([0, 1], Day(20).Solve().Legs.Select(visit => visit.Stop!.Value));
    }

    [Fact]
    public void A_stop_can_require_a_mode()
    {
        var schedule = new TestDay().Stop(by: TravelMode.Walk).Travel(0, 1, drive: 2, walk: 14, transit: 5).Solve(new ModeSet(true, false, true));

        Assert.Equal("walk 09:00-09:14 to 0", TestDay.Describe(schedule));
    }

    [Fact]
    public void Walks_when_transit_is_required_but_there_is_none()
    {
        var schedule = new TestDay().Stop(by: TravelMode.Transit).Travel(0, 1, drive: 2, walk: 14).Solve();

        Assert.Equal("walk 09:00-09:14 to 0", TestDay.Describe(schedule));
    }

    [Fact]
    public void Skips_only_the_stops_that_cannot_be_reached()
    {
        var schedule = new TestDay().Stop().Stop().Stop(isFinal: true).Travel(0, 1, walk: 5).Travel(1, 3, walk: 5).Solve();

        Assert.Equal([0, 2], schedule.Legs.Select(visit => visit.Stop!.Value));
        Assert.Equal([1], schedule.Skipped);
    }

    [Fact]
    public void Two_opt_is_never_worse_than_greedy_and_close_to_the_best_order()
    {
        var random = new Random(20261216);
        var (greedyGap, solvedGap, optimal) = (0.0, 0.0, 0);
        const int Days = 300;
        for (var i = 0; i < Days; i++)
        {
            var scheduler = RandomDay(random).CreateScheduler();
            var greedy = scheduler.Score(Play(scheduler, RouteOptimizer.Greedy(scheduler)));
            var solved = scheduler.Score(RouteOptimizer.Solve(scheduler));
            var best = Orders(scheduler.Problem).Min(order => scheduler.Score(Play(scheduler, order)));

            Assert.True(solved <= greedy + 1e-6, $"Day {i}: {solved} is worse than greedy's {greedy}");
            Assert.True(solved >= best - 1e-6, $"Day {i}: {solved} is better than the best of all orders, {best}");
            greedyGap += greedy / best - 1;
            solvedGap += solved / best - 1;
            optimal += solved <= best + 1e-6 ? 1 : 0;
        }

        TestContext.Current.TestOutputHelper!.WriteLine(FormattableString.Invariant(
            $"Greedy is {greedyGap / Days:P1} from the best order on average, 2-opt {solvedGap / Days:P1}; {optimal} of {Days} optimal"));
        Assert.InRange(solvedGap / Days, 0, 0.05);
    }

    private static TestDay Line(params int[] positions)
    {
        var day = new TestDay();
        int[] all = [0, .. positions];
        for (var a = 0; a < all.Length; a++)
        {
            if (a > 0)
            {
                day.Stop();
            }

            for (var b = 0; b < a; b++)
            {
                day.Travel(a, b, walk: Math.Abs(all[a] - all[b]));
            }
        }

        return day;
    }

    private static TestDay RandomDay(Random random)
    {
        var count = random.Next(3, 7);
        var day = new TestDay { Deadline = random.Next(3) == 0 ? TestDay.At("12:00") : null };
        var points = Enumerable.Range(0, count + 1).Select(_ => (X: random.NextDouble() * 30, Y: random.NextDouble() * 30)).ToArray();
        for (var stop = 0; stop < count; stop++)
        {
            var opens = random.Next(9 * 60, 13 * 60);
            var hasWindow = random.Next(3) == 0;
            day.Stop(
                service: random.Next(0, 40),
                priority: random.Next(1, 4),
                isFinal: stop == count - 1 && random.Next(2) == 0,
                open: hasWindow ? TestDay.Clock.Format(opens) : null,
                close: hasWindow ? TestDay.Clock.Format(opens + random.Next(10, 60)) : null);
        }

        for (var a = 0; a <= count; a++)
        {
            for (var b = 0; b < a; b++)
            {
                var distance = Math.Sqrt(Math.Pow(points[a].X - points[b].X, 2) + Math.Pow(points[a].Y - points[b].Y, 2));
                day.Travel(a, b, walk: (int)(distance * 3) + 1, transit: (int)distance + random.Next(5, 15));
            }
        }

        return day;
    }

    private static Schedule Play(Scheduler scheduler, IEnumerable<int> order) => order.Aggregate(scheduler.Start(), scheduler.Visit);

    private static IEnumerable<int[]> Orders(RouteProblem problem)
    {
        var stops = Enumerable.Range(0, problem.Stops.Count).ToList();
        return from others in Permutations([.. stops.Where(stop => !problem.Stops[stop].IsFinal)])
               from finals in Permutations([.. stops.Where(stop => problem.Stops[stop].IsFinal)])
               select others.Concat(finals).ToArray();
    }

    private static IEnumerable<int[]> Permutations(int[] items) => items.Length == 0
        ? [[]]
        : items.SelectMany(item => Permutations([.. items.Where(other => other != item)]), (item, rest) => (int[])[item, .. rest]);
}
