# TTC data sources

Which TTC feeds exist, which ones this project uses, and why. Measured on 2026-12-12 (Saturday evening). Re-run the check at the bottom before relying on the numbers.

## Summary

- **Static timetable:** import the **merged "Complete GTFS"** feed. It is the only one that has the subway *and* matches the live data.
- **Live data:** we use `gtfsrt.ttc.ca` for trip updates. Its stop IDs match the merged feed; those from `bustime.ttc.ca` do not.

## Static feeds (GTFS)

All three are on Toronto Open Data under the [Open Government Licence – Toronto](https://open.toronto.ca/open-data-licence/). Their download URLs are in [server/src/Commute.Worker/appsettings.json](../server/src/Commute.Worker/appsettings.json).

| | [Merged](https://open.toronto.ca/dataset/merged-gtfs-ttc-routes-and-schedules/) (used) | [Surface, for BusTime](https://open.toronto.ca/dataset/surface-routes-and-schedules-for-bustime/) | [Main](https://open.toronto.ca/dataset/ttc-routes-and-schedules/) |
|---|---|---|---|
| File | `completegtfs.zip`, 68 MB | `surfacegtfs.zip`, 66 MB | `opendata_ttc_schedules.zip`, 52 MB |
| Last updated | 2026-11-04 | 2026-11-03 | 2026-12-11 |
| Service dates | Nov 1 – Dec 21 | Nov 1 – Dec 19 | **Dec 20** – Jan 2 |
| Subway | yes | no | yes |
| Routes | 230 | 225 | 224 |
| Stops | 9,462, plus 2,508 stations, entrances and indoor nodes | 9,075 | 9,331 |
| Trips | 104,068 | 97,356 | 199,156 |
| Stop times | 3,339,833 | 3,172,872 | 6,424,016 |
| Live trips matched | **1,400 of 1,400** | 1,400 of 1,400 | 1 of 1,400 |

The MobilityData catalogue lists the main feed (id 732) and the surface feed (id 2253, "Static feed for beta realtime feed"), but not the merged one.

### Things to know about the merged feed

- **It expires.** This version ends on 2026-12-21, and the TTC says it publishes a new one about every six weeks. `import-gtfs` warns when a feed has no service today.
- **Times go past midnight**, up to `31:01:49`.
- **No `transfers.txt`.** We compute walking links between stops within 400 m ourselves. The feed does have `pathways.txt` (walking inside stations), which is not imported.
- **2,144 nodes inside stations have no coordinates.**
- **Repeated paths.** Line 1 has 77 shape IDs but only 13 different paths.

## Live feeds (GTFS-Realtime)

No API key is needed for either site.

| Feed | URL | Contents on 2026-12-12 |
|---|---|---|
| BusTime trips | `https://bustime.ttc.ca/gtfsrt/trips` | about 1,400 bus and streetcar trips |
| BusTime vehicles | `https://bustime.ttc.ca/gtfsrt/vehicles` | about 1,400 vehicles, about 900 on a trip |
| BusTime alerts | `https://bustime.ttc.ca/gtfsrt/alerts` | 15 alerts |
| TTC trips | `https://gtfsrt.ttc.ca/trips/update?format=binary` | the same trips as BusTime |
| TTC subway trips | `https://gtfsrt.ttc.ca/trips/subway?format=binary` | 72 subway trips, all matched |
| TTC vehicles | `https://gtfsrt.ttc.ca/vehicles/position?format=binary` | the same vehicles as BusTime |

[gtfsrt.ttc.ca](https://gtfsrt.ttc.ca) also has alerts by mode, elevator outages and detours.

### Match rates

From `check-realtime` at 01:41 UTC on 2026-12-13:

| Static feed | Live feed | Scheduled trips | Routes | Stop ID exists | Same stop in trip |
|---|---|---|---|---|---|
| **Merged** | **TTC trips** | **1400/1400** | **155/155** | **99.9%** | **99.0%** |
| Merged | BusTime trips | 1400/1400 | 155/155 | 58.8% | 0.0% |
| Merged | TTC or BusTime vehicles | 869/869 | 155/155 | 57.8% | 0.0% |
| Surface | BusTime trips | 1400/1400 | 155/155 | 100.0% | 99.2% |
| Surface | TTC trips | 1400/1400 | 155/155 | 59.3% | 0.2% |
| Surface | TTC or BusTime vehicles | 869/869 | 155/155 | 99.8% | 86.6% |
| Main | any | 0.1% | 155/155 | 58–100% | 0.0% |

- **Never trust a stop ID just because it exists.** The surface and merged feeds number their stops differently but reuse the same numbers, so BusTime's stop `2438` is almost always a *different* stop in the merged feed. "Same stop in trip" compares the stop at the same position of the same trip, and is the column to look at.
- **Vehicle positions use the surface feed's stop IDs on both sites.** Use the vehicle's trip and coordinates instead. If the stop itself is needed, the surface feed's `stop_code` equals the merged feed's `stop_code` for 9,041 of its 9,075 stops.
- **Trips that don't match are extra trips** added that day (schedule relationship `NEW` or `DELETED`, with negative IDs). There were 15. No static feed can contain them.
- **The last 1% of stops** includes trips on detour, which call at different stops than scheduled.
- **The subway feed is intermittent.** Some requests return an empty but valid message (HTTP 200, 15 bytes), then the next one has data again. Keep the last good snapshot instead of treating empty as "no trains".

### Things to know about the trip predictions

Measured on 2026-12-13 (Sunday afternoon), while building live times.

- **Only times, no delays and no service date.** We compare with the timetable to get the delay, and take the service date that fits best.
- **Predictions reach about 30 minutes ahead**, the subway's about 15. Stops further on have none.
- **Lines 5 and 6 are in the subway feed**, although the timetable calls them trams.
- **Some trips aren't what they say.** Of about 1,770 surface trips, 60–69 were no longer updated. 53–56, such as route 31 on detour, had predictions that repeat the timetable for hours ahead. Of about 75 subway trips, only 27–34 were usable. We keep the scheduled times when the first prediction is more than 10 minutes early, 60 minutes late, 5 minutes in the past or 60 minutes ahead, or the last one is over.
- **Buses get earlier along the route**, so only a trip's first prediction tells whether it is the right trip.
- **The subway feed always says it is from this second**, even when its data hasn't changed. In one sample, about a quarter of its answers were empty.
- **Stop numbers don't always start at 1:** 6,693 trips in the merged feed start at 2. Match on the number itself, not on the position in the list.
- **The site refuses some default `User-Agent`s** with a 403, such as Python's. One that names the program works.

### Things to know about the alerts

We read `https://gtfsrt.ttc.ca/alerts/all?format=binary`. On 2026-12-13 it had 32 alerts, of which 18 were about service.

- **Most aren't about service.** 12 were elevators and escalators (`ACCESSIBILITY_ISSUE`) and 2 were surveys (`NO_EFFECT`).
- **Subway closures list every station of the closed section**, with route and stop IDs of the merged feed. "Between Warden and Kennedy" includes both ends, where trains may still run.
- **Platforms can be missing.** That closure left out stop `13865`, where westbound trains leave Kennedy. Use the station (`parent_station`) instead of the stop alone.
- **Detours only name the route**, and say the rest in text and on a web page.
- **Repeats:** work on four nights was four alerts with the same text. An announcement of it was a fifth.
- **Times are in `active_period`**, which the standard has replaced with `impact_period`. Without an end, nobody knows yet.

### Things to know about the vehicle positions

- **1,354 vehicles**, of which 1,092 were on a trip. All had a position, bearing and time, usually less than a minute old.
- **No subway trains.**

## Re-running the check

From `server/`. It needs no database, and downloads about 190 MB:

```bash
dotnet run --project src/Commute.Worker -- check-realtime                 # all three static feeds
dotnet run --project src/Commute.Worker -- check-realtime path/or/url.zip # a specific one
```

Without .NET installed, run `docker compose run --rm worker check-realtime` from the repo root.
