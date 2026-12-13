using BenchmarkDotNet.Running;
using Commute.Benchmarks;

switch (args)
{
    case ["latency"]:
        await LatencyRun.RunAsync();
        return 0;
    case ["plans"]:
        await PlanRun.RunAsync();
        return 0;
    case ["verify"]:
        return await VerifyRun.RunAsync() ? 0 : 1;
    case ["live"]:
        return await LiveRun.RunAsync() ? 0 : 1;
    default:
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
        return 0;
}
