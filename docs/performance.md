# Performance

How fast the transit router and the planner answer on the real TTC timetable. Measured on 2026-12-13, the router at commit `81b2155` and the planner at `d621206`. [Live times](#live-times) were measured later that day, against scheduled times in the same run.

## Summary

- **A query takes about 3.5 ms** (p50), and 95% of them take at most about 7 ms, on one thread. Late evening is no slower than rush hour.
- **The timetable loads in 5–7 seconds** and takes about 105 MB of memory.
- **A plan with 3 stops takes about 12 ms, and one with 10 stops 0.8 s.** Looking up new addresses comes on top: at most one per second.
- **Live times** usually make a plan 10–25% slower and a single search about 20–30%, but this varies a lot between runs. Each new snapshot takes about 50 ms to apply.
- **The answers are right:** all 2,000 searches match a search without any of the router's shortcuts.

## Latency

1,000 different trips per departure time, one at a time, on Wednesday 2026-12-09:

| Departure | p50 | p95 | p99 | Max | Mean |
|---|---|---|---|---|---|
| 08:00, rush hour | 3.43 ms | 6.46 ms | 8.42 ms | 16.83 ms | 3.46 ms |
| 22:30, late evening | 3.52 ms | 6.80 ms | 8.13 ms | 10.02 ms | 3.52 ms |

This is one of six runs that day. Over all of them, p50 was 3.2–4.0 ms, p95 6.1–7.8 ms and the maximum 8.7–28.7 ms.

- **Trips:** each end is a random point within about 400 m of a random stop, from a fixed seed, so every run uses the same ones. All of them had at least one journey, and 1.7–1.8 on average.
- **What is timed:** the whole search, from two coordinates to finished journeys with legs. It doesn't include HTTP or JSON.
- **Warm-up:** each set of trips runs once before it is measured. The first query after startup takes 55–100 ms, because .NET is still compiling the code and the day's trips are being indexed.

### Typical trips (BenchmarkDotNet)

| Trip | Departure | Mean | Standard deviation | Allocated |
|---|---|---|---|---|
| Union → Finch station | 08:00 | 1.71 ms | 0.07 ms | 1.2 KB |
| Union → Finch station | 22:30 | 1.88 ms | 0.07 ms | 1.2 KB |
| Scarborough Town Centre → Cloverdale Mall | 08:00 | 6.84 ms | 0.57 ms | 3.0 KB |
| Scarborough Town Centre → Cloverdale Mall | 22:30 | 5.47 ms | 0.10 ms | 3.0 KB |

## Whole plans

30 random plans per size, on Wednesday 2026-12-09 from 09:00, with every mode allowed and your own car:

| Stops | Median | p95 | Max |
|---|---|---|---|
| 3 | 12 ms | 21 ms | 29 ms |
| 5 | 51 ms | 132 ms | 176 ms |
| 10 | 808 ms | 1,468 ms | 1,475 ms |
| 15 (the most allowed) | 3,694 ms | 6,061 ms | 6,611 ms |

- **Stops:** random points within about 5 km of the start. A third of them have a time window of an hour.
- **What is timed:** the plan and both alternatives, with estimated walking and driving times. It doesn't include looking up addresses, reading the lines for the map, HTTP or JSON.
- **Over HTTP**, the README example took 25–38 ms with its addresses already looked up. On Windows, use `127.0.0.1` and not `localhost`, which adds 0.2 s for trying IPv6 first.

**How good are the orders?** On 300 random days with 3 to 6 stops, where every order can be tried, the result was 2.0% from the best one on average, and the best one in 261.

## Live times

One real snapshot of both feeds, with 1,618 delayed trips, on Sunday 2026-12-13 at 15:32. Each row compares the same searches or plans without and with it:

| | Scheduled | Live | Change |
|---|---|---|---|
| Query, p50 | 2.64 ms | 3.08 ms | +17% |
| Query, p95 | 4.96 ms | 5.55 ms | +12% |
| Plan with 3 stops, median | 7 ms | 8 ms | |
| Plan with 5 stops, median | 34 ms | 41 ms | +21% |
| Plan with 10 stops, median | 840 ms | 905 ms | +8% |
| Plan with 10 stops, p95 | 1,323 ms | 1,610 ms | +22% |

**It varies a lot.** This was the best of four runs that afternoon. The other three had two rounds of plans each:

| Live compared to scheduled | All four runs |
|---|---|
| Query, p50 | +17%, +22%, +29%, +76% |
| Plan with 5 stops, median | −2% to +25% |
| Plan with 10 stops, median | +8% to +19%, and +50% once |

Other programs were running on the laptop, and the search itself was the same in all of them, so the outliers are probably noise. We haven't found their cause.

The scheduled times are faster than in the tables above. That was another day of the week and another run, so only compare within a row.

**Applying a snapshot** in the API takes 47 ms (median; at most 75 ms, and 305 ms the first time, while .NET compiles the code). It allocates 13 MB, of which 4.5 MB stays in use until the next one. The surface feed has a new one about every 20 s.

The worker keeps its own copy of the timetable and uses about 210 MB; the API about 300 MB, with service alerts.

## Loading and memory

| | |
|---|---|
| Timetable | 9,462 stops, 104,040 trips, 3,119 patterns, 3,339,805 stop times, 100,886 footpaths |
| Load time, from PostgreSQL to ready | 4.5–7.4 s |
| Timetable in memory | 104 MB, and 107 MB after the queries |
| Peak memory of the benchmark process | about 190 MB |
| API container, after loading | about 250 MB |
| API container, after a feed swap under load | about 330 MB |

**Feed swap:** 4 clients sent requests without a pause while `import-gtfs --force` ran and the API switched to the new feed. All 39,446 requests succeeded with the same answer.

## Correctness on real data

The `verify` command repeats the 2,000 searches with a much simpler one that rides every trip of three days in each round. All 3,464 journeys had the same arrival times and transfers.

The `live` command does the same for 2,000 trips with the latest live delays. All 3,472 journeys matched, with 2,814 live rides in them. Three later runs matched too.

It runs on the loaded timetable, so it checks the search and not the import. Unit tests cover building the timetable, and compare the router with a search that tries everything on thousands of small random networks.

## Machine

- AMD Ryzen 7 5700U laptop (8 cores, 16 threads), 16 GB RAM, Windows 11, **on battery power**.
- Everything ran in Linux containers on Docker Desktop (WSL 2, 7.4 GB of memory), because Smart App Control blocked the benchmark program on Windows. There are no native Windows numbers.
- .NET 10.0.16 on Ubuntu 24.04 (`mcr.microsoft.com/dotnet/sdk:10.0`), PostgreSQL 17 in the container next to it.

## Not measured

- Many different queries at the same time. The feed swap test had 4 clients, but all asked for the same trip.
- What service alerts add. They are looked up only for the rides of a finished plan, not while searching.
- Live times at rush hour, when more trips have predictions, and memory over many hours of snapshots.

## Running it again

The database must be running with a feed imported. When the feed no longer covers 2026-12-09, change `Departures` in [RealTimetable.cs](../server/benchmarks/Commute.Benchmarks/RealTimetable.cs).

```bash
# From server/
dotnet run -c Release --project benchmarks/Commute.Benchmarks -- latency
dotnet run -c Release --project benchmarks/Commute.Benchmarks -- plans
dotnet run -c Release --project benchmarks/Commute.Benchmarks -- verify
dotnet run -c Release --project benchmarks/Commute.Benchmarks -- live       # with the worker running, for recent delays
dotnet run -c Release --project benchmarks/Commute.Benchmarks -- --filter "*"   # BenchmarkDotNet
```

If Smart App Control blocks it, run it in a container (PowerShell, from `server/`):

```powershell
docker run --rm --network commute_default -v "${PWD}:/src:ro" -e "ConnectionStrings__commutedb=Host=db;Database=commutedb;Username=postgres;Password=postgres" mcr.microsoft.com/dotnet/sdk:10.0 bash -c "mkdir /w && cd /src && tar --exclude=bin --exclude=obj -cf - . | tar -xf - -C /w && cd /w/benchmarks/Commute.Benchmarks && dotnet run -c Release -- latency"
```
