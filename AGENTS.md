# AGENTS.md

Guidance for AI coding sessions working in this repo. Read all of it before changing anything. If what you find in the code contradicts this file, trust the code, fix this file in the same session, and say so in your summary.

Last full audit: 2026-12-11, at commit `d6c9550`. Updated 2026-12-13 at the end of phase 5b (vehicles and alerts). File paths under `app/`, `components/` and `lib/` are relative to `web/`.

---

## 1. Goal

Turn this hackathon prototype ("Micro-Commute Optimizer") into a **real-time, transit-aware, multi-stop trip planner for Toronto**.

- **Frontend:** the existing Next.js 14 + TypeScript app stays as the UI, in `web/`.
- **Backend (new):** a C# / .NET 10 service under `server/` becomes the core (GTFS import, transit router, planner, live times and service alerts done):
  - GTFS static ingestion (TTC) into PostgreSQL + PostGIS
  - a RAPTOR transit router
  - the multi-stop trip optimizer (greedy construction + 2-opt improvement)
  - live TTC GTFS-Realtime ingestion
  - live map and analytics pushed over SignalR
  - LLM parsing and explanation via `Microsoft.Extensions.AI` (`IChatClient`), with a rule-based fallback

The product question it answers: *"Given my stops, time windows and deadline today, in what order and by what mode (TTC, walk, drive) should I do them, using live transit data?"*

---

## 2. Current state (honest)

### 2.1 Repo layout today

```
web/                         Next.js app
  app/page.tsx               single-page UI (client component)
  app/api/parse/route.ts     POST {text} -> {constraints}      (regex parser)
  app/api/plan/route.ts      POST {constraints} -> PlanWithAlternatives (passed on to BACKEND_URL)
  app/api/explain/route.ts   POST {plan, constraints} -> {explanation} (template text)
  components/                ChatBox, StopsEditor, PreferenceToggles, PlanCard, MapView (loads PlanMap,
                             the Leaflet part, in the browser only), TelemetryDemo, PersonalizationPanel
  lib/schema.ts              zod schemas = THE API CONTRACT (see section 4)
  lib/planMap.ts             markers and lines of a plan
  lib/planFormat.ts          durations, costs, dates, live labels and the "Open in Uber" link
  lib/parser.ts              rule-based text parser
  lib/personalization/       localStorage telemetry + Laplace-smoothed mode weights (the weights are unused)
  lib/__tests__/             tests of the parser, contract, plan proxy, map and formatting
server/                      .NET 10 solution (see 3.1)
docker-compose.yml           db, api, worker, web without Aspire
docs/data-sources.md         which TTC feeds match each other, and their quirks
docs/performance.md          latency of the router and planner, live snapshots, load time and memory on the real feed
.github/workflows/ci.yml     build + test for server/ and web/
```

The git repo root is this folder (`Micro-travel-Optimizer/`). The parent folder `micro-commute/` contains only this folder.

**What the backend does today:**

- `GET /health` (includes a database check), `GET /alive`, `GET /api/version`.
- `GET /api/stops/near?lat&lon&radius`, `GET /api/routes`, `GET /api/routes/{id}/shape` (GeoJSON), from the active GTFS feed. They return 503 until a feed is imported. Errors use the contract's `{ "error": string }`.
- `GET /api/transit/route?fromLat&fromLon&toLat&toLon&departAt`: journeys by transit from the published timetable, as a bare array, fastest first. `departAt` is Toronto local time without an offset. Returns 400 for bad input or a date outside the feed, 503 while no timetable is loaded, and `[]` when there is no journey.
- The worker's `import-gtfs` command loads a feed into the `gtfs` schema and computes `footpaths` (stop pairs within 400 m). The `check-realtime` command measures how well live IDs match a static feed.
- `POST /api/plan`: the multi-stop planner, with the contract of section 4. Bad input is a 400; anything that doesn't work out in the plan is a note in a 200. It works without a feed, a database or the internet, with estimates and notes.
- The worker without a command polls the TTC's live trip predictions, service alerts and vehicle positions. The API applies the delays and alerts to journeys and plans. Nothing reads the vehicle positions and the delay history yet (phase 6).
- `GET /api/realtime/status`: for each prediction feed and the alerts, the age of the data, whether it is in use, and how many trips were live or rejected, and why. Start here when live times look wrong. It doesn't cover vehicles.
- The website only calls `POST /api/plan`, through its own `/api/plan`. Parsing and the summary text are still in Next.js.

**How the import works:** everything is one transaction: COPY, reference checks, footpaths, delete the old feed's rows, activate the new feed. Every `gtfs` table has `feed_id` first in its key, and only the active feed (`feeds.is_active`) has rows. There are no foreign keys; the importer checks references. Real merged feed, 2026-12-12: 3,339,833 stop times, 104,068 trips, 100,886 footpaths, in 29–48 s including the download.

**How the router works** (`Commute.Core/Transit/`):

- **Timetable:** `TimetableBuilder` groups trips into RAPTOR patterns by service, stop sequence and pick-up/drop-off rules, and splits a pattern where trips overtake. `ServiceWindow` selects what runs around a date: that service day, the previous one's trips after midnight, and the next one.
- **Every run must stay in order (no trip overtakes an earlier one).** The router's binary search and its correctness depend on it.
- **Two times per stop and round:** arrival by ride, and ready to board. Footpaths stop at 400 m and don't chain, so a single time would lose valid journeys. The comment on `RaptorRouter` explains it; don't simplify it away.
- **Choices:** at most 5 rides, 800 m to and from stops, walking the whole way only up to 2 km, arrival within 12 hours, and no minimum time for changing. All but the last are in `RaptorOptions`. The result is a pure Pareto set, so a direct trip tomorrow morning can appear next to one with a transfer tonight.
- **Loading:** `TimetableRefreshService` loads the active feed at startup and checks every 30 s (`Transit:FeedCheckInterval`) for another one. `TimetableProvider.Router` is swapped in one step; read it once per request.

**How live times work** (`Commute.Core/Transit/Live/`, `Commute.Infrastructure/Realtime/`):

- **Worker:** `LiveFeedPoller` runs a loop for each `ILiveFeedReader`: surface, subway and vehicles every 20 s, alerts every minute. Add a new feed as another reader. `PredictionMatcher` turns predictions into delays per stop, and `LiveSnapshotStore` replaces that feed's rows in the `realtime` schema (`snapshots`, `trip_delays`) in one transaction. An empty answer is ignored and the last good one stays.
- **Matching:** by trip ID and stop number, checked against the stop ID. The feeds have no service date, so it is the one that fits best. `PredictionLimits` has the limits for rejecting a trip. Too early or too late is judged on the first prediction only, because buses drift away from the timetable along the route. The reasons are in [docs/data-sources.md](docs/data-sources.md).
- **Around the predictions:** a late trip stays late after its last prediction, an early one goes back to the timetable. Times never go backwards along a trip. Such a ride is `scheduled` but has a `delay_min`.
- **API:** `LiveTimetableService` checks the database every 5 s, builds `LiveTimetable` for today and tomorrow, and swaps it in as `LoadedTimetable.Live`. Read `LoadedTimetable` once per request. `LiveTimes` (an `ITripTimes`) keeps delays only for trips that have them.
- **Freshness:** data older than 3 minutes (`Realtime:MaxAge`) is dropped per feed, even when the database is down, and so is data matched to another GTFS feed. A ride within the next 30 minutes then gets a note.
- **Alerts:** `AlertFeedReader` drops what doesn't disturb a ride (elevators, surveys) and what is over, and merges repeats. `ServiceAlertService` swaps them in as `LoadedTimetable.Alerts`, and drops them after 30 minutes without an update. Null means unknown, and empty means that there are none.
- **Which rides an alert is about** (`AlertIndex`): its route, its time, and its stops if it lists any. When the stops are a section of the line, the ride has to pass two of them, because trains still run up to its edge. Each stop stands for its whole station, because the TTC leaves out platforms.
- **Closed rides:** with a "no service" alert a ride is never `live`, because the TTC predicts trains there too. The planner doesn't avoid it (decided by the user).
- **Vehicles:** `realtime.vehicle_positions_latest` has the last position of each bus and streetcar, without a stop. They are removed after 15 minutes. The subway has none.
- **Delay history:** `RealtimeMaintenance` adds a row per route to `realtime.delay_history` every 5 minutes, and keeps 7 days. It is one look at the trips that have left their first stop, not an average over the 5 minutes. On time means from 1 minute early to 5 minutes late.

**How the planner works** (`Commute.Core/Planning/`):

- **`TripPlanner`** runs a request: locate the places, prepare the travel times, search, write the contract's plan. `PlanInput` validates first.
- **Time** is whole minutes since midnight on the plan's date (`PlanClock`), counting on past 24:00. Leaving is rounded down and arriving up.
- **`Scheduler`** plays a given order of stops forward and picks the best way to travel for each leg, so the order decides everything. `RouteOptimizer` finds the order: greedy, then 2-opt that reverses part of the order and plays the rest of the day again.
- **`ScoreWeights`** turns everything into minutes: waiting × 0.5, lateness × 30, 10 per level of priority out of order, transfers, dollars, and 20 for each place a mode is lower in `modePriority`.
- **`PlanSearch`** solves for the user's weights, for time and for money. The plan and its alternatives are picked from everything found.
- **Transit is never put in a time matrix.** `TransitTravelTimes` asks the router for the exact minute, and reuses an answer within one request only until the first of its journeys has left.
- **Your own car** is used for every leg or for none, except for stops with their own `by`. A ride service can be used for any leg.
- **Places** (`Commute.Core/Geocoding/`): coordinates in the request, then whole TTC names, then Nominatim through a cache in `geocoding.lookups`. An address only matches with the same house number and street, because Nominatim answers with any part of the street when it doesn't know the number.
- **Nominatim's limit** of one request per second is kept by `PacingHandler`. It must stay the innermost handler: `ServiceDefaults` adds retries to every client, and those have to wait too.
- **Lines on the map:** `ShapeCutter` matches all stops of a trip to its shape in order, because a shape can pass the same place twice.
- **Assumptions, not data:** the parking price, pickup time, traffic factors and ride prices in `PlannerOptions`.

### 2.2 What actually happens when you click "Plan My Day"

1. `/api/parse` runs the regex parser in `lib/parser.ts` (`parseConstraints`). It **does not call any LLM.** It understands only a narrow set of phrasings ("from X at …", "pick up … at X around …", "then X for …", "home near X by …"). Every stop gets `service_min: 20`; "for N minutes" is not parsed. The date and the choice of car aren't in the text, so the page keeps them when you parse again.
2. `/api/plan` passes the request on to the backend's `/api/plan` (2.1). The backend's 400 messages are shown as they are; if it can't be reached, crashes or takes over 60 s, the website shows its own message (502 or 504) and logs the cause.
3. `/api/explain` returns a fixed template string (`generateFallbackExplanation`). No LLM is involved. It doesn't look at the alternatives, and says the plan finishes by the deadline even when it doesn't.
4. `MapView` draws only what is in the plan: numbered markers in plan order, TTC rides along their `geometry` in the route's colour, and walking, driving and estimated transit as dashed straight lines. It never looks up a place.
5. `PlanCard` shows costs, TTC steps, "Live · 3 min late" labels, TTC alerts under the rides they are about, "Estimated" labels and, for ride services, "Open in Uber". That link is undocumented: `https://m.uber.com/looking` with `pickup` and `drop[0]` as JSON with `latitude` and `longitude`. On 2026-12-13 it worked without an account or client ID, and Uber ignored any name sent with it. The documented `m.uber.com/ul` link lost both places in a desktop browser.

### 2.3 Known bugs and gaps

- **Personalization is not used for planning**, by the user's decision, and the panel says so. `computeModeWeights` has no callers outside its tests. Its weights are higher for preferred modes, while the planner's scores are better when lower.
- **Live times reach about 30 minutes ahead** (the subway about 15), because the TTC predicts no further. Later rides are scheduled.
- **The subway feed's age can't be trusted.** It stamps every answer with the current time, also when nothing changed. Only predictions that lie in the past give old data away.
- **A trip that disappears from the live feed** goes back to its scheduled times with the next snapshot, even if it was late.
- **Closures and detours only give a warning.** The planner still uses closed sections and stops that a detour skips, and knows nothing about shuttle buses. Extra trips the TTC adds aren't in the timetable and are only counted.
- **Alerts are as good as what the TTC sends.** Most detours name the whole route, so they also show on rides that the detour doesn't touch.
- **Short-walk preference needs telemetry.** `computeModeWeights` returns neutral weights early when there is no telemetry, before it applies the short-walk preference. The test for it is marked `it.fails` in `model-shortwalk.test.ts`; turn it back into `it` when you fix this.
- **Logging:** `lib/parser.ts` logs the user's whole text and the parsed stops, places included, to the web server's console. Phase 7 replaces it; remove the logging before any deployment.
- **Can't be edited on the page:** the start, the start time and the deadline. Change the text and parse it again, which discards edits to the stops.
- **Vulnerable npm packages:** `npm audit` reports known issues, including a critical one in `next` 14.0.0 (a fix is available within 14.2.x). Not addressed yet; do it before any deployment.
- **Old token in git history:** early commits contain a `REPLICATE_API_TOKEN`. The user confirmed on 2026-12-12 that it has expired, so history was left as is. Replicate is no longer used.

### 2.4 Test baseline (2026-12-13, end of phase 5b)

- **`web/`:** `npx tsc --noEmit` and `npm run lint` are clean, and `next build` works. `npm test`: **73/73 pass**, counting one `it.fails` test that documents the short-walk bug in 2.3. The components have no tests of their own.
- **In a browser:** headless Chrome against `docker compose`, with no API keys and the real timetable: the README demos, a ride service, a missed deadline, an unknown address, bad input, typing partial times, a dark theme, a 390 px wide screen, and stopping and restarting the API. In phase 5 only the live labels, the alerts and the note about missing live data were checked, on a wide and a 390 px screen.
- **`server/`:** `dotnet build` has 0 warnings. **361/361 tests passed**, run in the Linux SDK container because Smart App Control can block them on Windows (see 2.6).
- **Real TTC feed:** `verify` matched on all 3,464 journeys of 2,000 searches. Of 150 random trips, all 100 transit legs of `/api/plan` were also in `/api/transit/route`, and the lines of their 263 rides ended at most 87 m from the stops.
- **Live times on the real feeds:** `live` matched on all 3,472 journeys of 2,000 searches. A separate decoder of the raw feeds agreed with all 113 live surface departures and 113 arrivals to the second, and with 22 of 22 subway departures within 61 s (subway snapshots can't be lined up exactly). With the worker stopped, both feeds were dropped after 3 minutes and a plan was the same as without live times.
- **Alerts, vehicles and history on the real feeds:** a separate script applied the TTC's alerts to 1,682 rides of random journeys, 545 of them with alerts, and agreed on all. The closure of Line 2 from Warden to Kennedy that day was on plans through it in both directions, and not on those to Warden or after it ended. All 1,371 vehicles were the same as in the TTC's text feed. The history had 845 surface trips where a separate count of the raw feed gave 863, before leaving out those too early or late.
- **Speed:** a plan with 3 stops takes about 12 ms, and one with 10 stops 0.8 s ([docs/performance.md](docs/performance.md)).
- **Not checked:** OpenRouteService with a real key (tests use made-up answers), and `calendar_dates` exceptions on real data, because the TTC feed has none. Live times were only tried on one Sunday afternoon: not at rush hour, after midnight, or for many hours in a row. The clock change is only tested with made-up data. One real cancelled trip was recognised, but no plan with it was checked. The 7-day limit of the history has only been tested with made-up rows.
- **Aspire** has not been run since phase 2. Then it started the compose database, the API (serving the imported feed) and the website. Smart App Control blocked the worker, and on an earlier run the API too.
- **The GitHub Actions workflow** passed (both jobs) for phases 1 to 4b. Phase 5 is not pushed.

### 2.5 README accuracy

These parts of `README.md` are still exaggerated or untrue. The rest was corrected in phase 4b, and phase 8 does the full rewrite:

- `CONTRIBUTING.md` and `LICENSE` (neither file exists), and the support links, which point to a placeholder account
- the frontend performance numbers (bundle size, `React.memo`, 60 fps) and "zero runtime errors", which nobody has measured
- the list of design patterns

### 2.6 Dev machine notes (as of 2026-12-12)

Node v24, .NET SDK 10.0.405 and Docker Desktop are installed. The integration tests, Aspire and compose all need Docker to be running.

**Smart App Control is on** and blocks unsigned files it doesn't recognise, with "An Application Control policy has blocked this file". It hit the `CsvHelper` package (replaced by our own `CsvReader`) and, intermittently, our own freshly built `Commute.*` files: the same tests can pass and then be blocked after the next build. Don't try to get around it or turn it off; that's the user's decision. Building on Windows works. Run the backend with `docker compose`, and the tests and `dotnet ef` in the Linux SDK container (section 7).

The ASP.NET Core development certificate is deliberately **not trusted** on this machine. The user declined the Windows prompt, so don't run `dotnet dev-certs https --trust` or `aspire run`, which ask again. `Commute.AppHost` runs over http and sets `ASPIRE_SUPPRESS_CLI_RUN_HOOK` so that `dotnet run` doesn't ask.

---

## 3. Target architecture

```
Browser (Next.js UI, Leaflet + OSM tiles)
   │  same-origin REST: /api/parse, /api/plan, /api/explain   (Next route handlers proxy to backend)
   │  WebSocket: SignalR /hubs/live                            (direct to backend, CORS-allowed origin)
   ▼
server/ (.NET 10, ASP.NET Core minimal APIs)
   ├─ Planner      greedy + 2-opt over a time-dependent cost function
   │     └─ ITravelTimeProvider ─┬─ transit: ITransitRouter (RAPTOR, + realtime delays)
   │                             └─ walk/drive: IStreetRouter (ORS if key, else haversine)
   ├─ IGeocoder    TTC stop-name match → Nominatim (cached, ≤1 req/s) → explicit "not found"
   ├─ Transit      GTFS import (Npgsql COPY) → PostGIS; in-memory RAPTOR timetable
   ├─ Realtime     BackgroundService polling TTC GTFS-RT (TripUpdates, VehiclePositions, Alerts)
   ├─ Live         SignalR hub: vehicle positions, alerts, delay analytics
   └─ AI           IConstraintParser / IPlanExplainer: IChatClient (Ollama) → rule-based fallback
   ▼
PostgreSQL + PostGIS (docker compose locally; Testcontainers in tests)
```

### 3.1 Backend layout (update this section if it changes)

```
server/
  Commute.slnx
  global.json                  .NET 10 SDK, and Microsoft.Testing.Platform as the test runner
  Directory.Build.props        net10.0, Nullable, ImplicitUsings, warnings as errors
  Directory.Packages.props     central package versions (EF Core and Npgsql stay on 10.x)
  dotnet-tools.json            dotnet-ef
  Dockerfile                   builds the API or the worker (build arg PROJECT)
  src/Commute.AppHost/         .NET Aspire: compose database, API, worker, Next.js app
  src/Commute.ServiceDefaults/ OpenTelemetry, health checks, resilience
  src/Commute.Api/             minimal API endpoint groups; later SignalR hubs
  src/Commute.Worker/          reads the live feeds; import-gtfs and check-realtime commands
  src/Commute.Core/            no I/O: Transit/ (timetable, RAPTOR, Live/ for delays and alerts), Planning/ (optimizer, costs, notes),
                               Geocoding/ (TTC names, choosing between places), Contracts/ (JSON of /api/plan)
  src/Commute.Infrastructure/  Persistence/ (EF Core), Gtfs/ (import), Transit/ (load and swap the
                               timetable, shapes), Geocoding/ (Nominatim, cache), Streets/ (OpenRouteService),
                               Planning/ (registration), Realtime/ (protobuf schema, live feeds, delays, alerts, vehicles, history, match check); later LLM clients
  tests/Commute.Tests/         xUnit v3 unit tests + Testcontainers integration tests
                               (integration tests have the trait Category=Integration)
  benchmarks/Commute.Benchmarks/ BenchmarkDotNet, plus latency, plans, live and verify on the real feed
contracts/fixtures/            shared request/response JSON used by BOTH vitest and xUnit
```

`Core` depends on nothing else. `Infrastructure` depends on `Core`. `Api` and `Worker` depend on `Core`, `Infrastructure` and `ServiceDefaults`. Keep the optimizer and RAPTOR free of EF and HTTP so they can be unit-tested with in-memory data.

**Migrations** run at startup only when `Database:MigrateOnStartup` is true: that's the default in Development, and compose sets it. `import-gtfs` also applies them.

**One local database:** compose's `db` on `localhost:5432`. It's the default for the API and the worker in Development, and the AppHost starts it. Override it with `ConnectionStrings__commutedb`.

### 3.2 Frontend ↔ backend wiring

- `/api/plan` was moved in phase 4b; `/api/parse` and `/api/explain` follow in phase 7.
- Move one endpoint at a time. When the backend serves an endpoint, replace the body of the matching `app/api/*/route.ts` with a thin proxy to `process.env.BACKEND_URL`, like `app/api/plan/route.ts`. Compose and the AppHost set it; the default is the API of compose, `http://127.0.0.1:8080`. Keep the TS implementation only until the C# port passes the ported tests, then delete it in the same PR as the proxy switch. This keeps REST same-origin and avoids CORS.
- SignalR connects from the browser directly to the backend (`NEXT_PUBLIC_BACKEND_URL`). The backend allows only the configured frontend origin.
- Map markers and polylines must come from **coordinates and geometry returned by the backend**, never from geocoding again in the browser.

---

## 4. API contract (preserve it)

Source of truth: [lib/schema.ts](web/lib/schema.ts) (zod), and its C# copy in [PlanContract.cs](server/src/Commute.Core/Contracts/PlanContract.cs). Both are tested against `contracts/fixtures/`. The frontend depends on these shapes:

- `POST /api/parse` `{ text }` → `{ constraints: Constraint }`
- `POST /api/plan` `{ constraints: Constraint }` → `PlanWithAlternatives` = `{ plan, alternatives: { faster?, cheaper? }, feasibility_notes? }`
- `POST /api/explain` `{ plan, constraints }` → `{ explanation: string }`
- Errors: HTTP 400/500 with `{ error: string }`.

Gotchas for the C# DTOs:

- **The JSON casing is mixed.** Most fields are snake_case (`start_after`, `must_end_by`, `arrive_window`, `service_min`, `is_final`, `depart_time`, `arrive_time`, `total_minutes`, `feasibility_notes`), but `Preferences` fields are camelCase (`modePriority`, `minimizeTransfers`, `minimizeCost`, `avoidHighways`). **Don't set a global naming policy.** Put `[JsonPropertyName]` on every property and test round-trips against `contracts/fixtures/`.
- zod `.nullable().optional()` means the field may be **missing or `null`**. Accept both.
- `arrive_window` is a 2-element JSON array of `"HH:MM"` strings. `mode`/`by` ∈ `"transit" | "drive" | "walk"`. `priority` ∈ 1..3 (1 = most important).
- Times are local wall-clock `"HH:MM"`, on the optional `date` of the request or else **today in `America/Toronto`**. Never emit `"24:xx"`.
- **Use `ContractJson.Options`** for these types. It leaves out missing values, because most optional zod fields don't accept `null`.
- `total_minutes` is the sum of the legs' `minutes`, so without time spent or waiting at stops.
- A ride step has `timing` (`"live"` or `"scheduled"`) and `delay_min`, which is already included in its times. Live means that the **boarding** time is a current prediction. `/api/transit/route` has the same as `timing` and `delayMinutes`.
- A ride step can have `alerts` (`effect`, `text`, `url`), the worst first. A `no_service` one is also in `feasibility_notes`. `/api/transit/route` has the same `alerts`, as an empty list when there are none.
- Legs carry `from`/`to` `StopRef`s with `lat`/`lon`. The backend must always fill these in, because the map depends on them.

Changing the contract:

- Adding optional response fields is non-breaking (the frontend doesn't validate responses). Still add them to `lib/schema.ts`.
- Renaming or removing fields, or adding required request fields, is a breaking change. Only do it when a feature needs it, and update `lib/schema.ts`, the affected components and the fixtures **in the same session**.
- `GET /api/config` was never part of the contract. Phase 1 deleted it because it sent API keys to the browser.

---

## 5. Constraints (non-negotiable)

1. **No paid APIs.**
   - **Map tiles:** OpenStreetMap via Leaflet, with attribution shown. Follow the OSM tile usage policy (no bulk or prefetch).
   - **Geocoding:** match TTC stop names first (GTFS `stops` in PostGIS). Then try **Nominatim**, which must be cached (persist results), globally rate-limited to **at most 1 request per second**, and sent with a real identifying `User-Agent` (app name + contact from config, never a personal email hardcoded in source). If both fail, return an explicit "couldn't locate X" feasibility note. **Never silently default to downtown.**
   - **Walk/drive times:** use the OpenRouteService free tier only if `ORS_API_KEY` is set. Otherwise use haversine estimates (`StraightLineStreetRouter`). ORS has daily and per-minute quotas, so cache results and prefer its matrix endpoint for N×N.
   - **LLM:** `Microsoft.Extensions.AI` `IChatClient`, with **Ollama by default** (configurable model and endpoint). The rule-based parser and template explainer are **always available**, used when the LLM is off, times out or returns invalid output.
   - **Removed:** Mapbox and Replicate (both in phase 1). Don't add them back. The user plans to use a different AI model; phase 7 adds it behind `IChatClient`.
2. **Every external dependency sits behind an interface with a working fallback.** The app must start and produce a plan with **zero API keys and no network beyond localhost** (degraded, clearly labelled). Leg `notes` say when a time is estimated or scheduled rather than live.
3. **Preserve the frontend API contract** (section 4) unless a change is explicitly required. If it changes, update the frontend in the same session.
4. **Never claim features in the README that don't exist.** When you add a feature, update the README only after it works and is tested. When you notice a false claim, remove it.
5. **Secrets:** never commit, print or log values from `.env.local`, user-secrets or environment variables. `web/.env.local` exists locally and is gitignored; treat anything in it as secret. `web/.env.example` lists the names only. Secrets never go to the browser.

---

## 6. Conventions

### Backend (.NET)

- **Framework and build:** .NET 10. `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, set once in `Directory.Build.props`. Don't suppress warnings to get a green build; fix them.
- **APIs:** ASP.NET Core minimal APIs, grouped with `MapGroup`, using typed results. No MVC controllers.
- **Data:** EF Core + Npgsql + NetTopologySuite (`UseNetTopologySuite()`), SRID 4326, GiST indexes on geometry columns, migrations checked in. For bulk GTFS loads (millions of `stop_times` rows), use **Npgsql binary COPY**, not EF `AddRange`.
- **RAPTOR:** runs on in-memory arrays, never on per-query database round-trips. After changing the router, the timetable or live times, run `verify` and `live` on the real feed as well as the tests.
- **Async and configuration:** async all the way down, pass `CancellationToken` everywhere, `IOptions<T>` for configuration, `IHttpClientFactory` for HTTP, `TimeProvider` for anything time-dependent (so tests can control "now").
- **Tests:** xUnit. Unit tests for the optimizer, RAPTOR (hand-built tiny networks with known answers) and parsers. Integration tests with **Testcontainers** against a real PostGIS image. Use a small fixture GTFS feed checked into the tests, never the full TTC feed. Fake `IChatClient`, `IGeocoder` and HTTP handlers. No test may hit the real internet.

### Frontend (Next.js)

- **Contract:** keep `lib/schema.ts` as the frontend's copy of the contract.
- **Before you finish:** run `npx tsc --noEmit`, `npm test` and `npm run lint` in `web/`.
- **New UI:** Leaflet / react-leaflet, Tailwind. SignalR client is `@microsoft/signalr`.

### Commits

- **Small, focused commits**, one logical change each, with a conventional prefix (`feat:`, `fix:`, `test:`, `docs:`, `chore:`, `refactor:`). The build and tests must pass at every commit.
- **Commit and push only when the user asks.** Don't commit straight to `main`. Phase 1 is on `phase-1-scaffold` (from `heavy-updates`); phase 2 is on `phase-2-gtfs-import`, on top of it; phase 3 is on `phase-3-raptor`, on top of that; phase 4a is on `phase-4a-planner`, on top of that; phase 4b is on `phase-4b-web`, on top of that; phase 5a is on `phase-5a-live-times`, on top of that; phase 5b is on `phase-5b-vehicles-alerts`, on top of that.

---

## 7. Commands

```bash
# Whole stack (repo root, Docker running)
dotnet run --project server/src/Commute.AppHost   # web :3000, API :5154, dashboard :15065
docker compose up --build                         # web :3000, API :8080 (no .NET needed)

# Frontend (from web/)
npm install
npm run dev                        # http://localhost:3000; planning needs the API: docker compose up -d api
npx tsc --noEmit
npm test                           # everything, once (npm run test:watch to watch)
npm run lint
npm run build

# Backend (from server/, so global.json applies)
dotnet build
dotnet test                        # needs Docker running for the integration tests
dotnet run --project src/Commute.Worker                  # polls the live feeds until you stop it
dotnet run --project src/Commute.Worker -- import-gtfs [url-or-path] [--force]   # default: the merged TTC feed
dotnet run --project src/Commute.Worker -- check-realtime [url-or-path ...]      # default: all three TTC feeds
dotnet run -c Release --project benchmarks/Commute.Benchmarks -- latency         # or plans, verify, live (needs recent live data), or --filter "*" for BenchmarkDotNet
dotnet tool restore
dotnet ef migrations add <Name> --project src/Commute.Infrastructure --output-dir Persistence/Migrations
```

```powershell
# Backend tests when Smart App Control blocks them (PowerShell, from the repo root). For the benchmarks, see docs/performance.md
docker run --rm -v "${PWD}:/src:ro" -v /var/run/docker.sock:/var/run/docker.sock -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal mcr.microsoft.com/dotnet/sdk:10.0 bash -c "mkdir /w && cd /src && tar --exclude=bin --exclude=obj -cf - server contracts | tar -xf - -C /w && cd /w/server && dotnet test -c Release"
```

Update this section whenever a command changes.

---

## 8. Roadmap

Do phases in order. Each phase ends with a green build and tests, an updated section 2 ("Current state") in this file, and README changes limited to what now really works.

### Phase 1: Scaffold (done 2026-12-12)

- **Delivered:** the `web/` + `server/` split, the .NET 10 solution in section 3.1, `/health`, `/api/version`, the PostGIS migration, Testcontainers tests, compose, CI, and the removal of Mapbox, `/api/config` and the scratch files. See 2.4 for what was verified.
- **Moved to phase 4:** the C# contract DTOs and `contracts/fixtures/`, which weren't part of the phase 1 request. Nothing needs them until the backend serves `/api/plan`.

### Phase 2: GTFS import (done 2026-12-12)

- **Delivered:** the import, footpaths, the three endpoints and `check-realtime` (2.1), and [docs/data-sources.md](docs/data-sources.md), which explains why the merged "Complete GTFS" feed was chosen.
- **The feed expires on 2026-12-21.** Re-run `import-gtfs` when the TTC publishes the next one; it warns when the active feed has no service today.

### Phase 3: RAPTOR router (done 2026-12-13)

- **Delivered:** the timetable, router, hot swap and endpoint described in 2.1, a brute-force comparison in the tests, and benchmarks with results in [docs/performance.md](docs/performance.md).
- **Changed from the original plan:** the endpoint is a `GET`, and leg geometry moved to phase 4.

### Phase 4a: Planner backend (done 2026-12-13)

- **Delivered:** the contract in C# with shared fixtures, the planner, geocoding, costs, ride lines and `POST /api/plan` (2.1).
- **Decided by the user:** an optional `date`, blank for today. Driving is your own car by default, or a ride service with our own price estimate (no live Uber or Lyft prices). Personalization stays out of planning. Nominatim gets the GitHub repo URL as contact.
- **Not in it:** live delays, avoiding highways (a note says so), a minimum time for changing vehicles, and leaving later to avoid waiting at a stop.

### Phase 4b: Website on the new planner (done 2026-12-13)

- **Delivered:** the proxy, the map from plan data, costs, TTC steps and "Open in Uber" on the plan card, the date, the choice of car, real time inputs, and README demos with real output (2.2).
- **Deleted:** the TypeScript planner, geocoder, OpenRouteService client, scoring and feature flags, with their tests. The parser stays until phase 7.
- **Not in it:** the summary text (2.2), which phase 7 replaces.

### Phase 5a: Live times (done 2026-12-13)

- **Delivered:** polling, matching, delays in journeys and plans, labels on the plan card, the fallback to the timetable, and `/api/realtime/status` (2.1).
- **Not in it:** trips the TTC adds, which aren't in any timetable.

### Phase 5b: Vehicles and alerts (done 2026-12-13)

- **Delivered:** service alerts on plans and journeys, the latest vehicle positions, and a week of delays per route (2.1).
- **Decided by the user:** closures only give a warning. The planner doesn't route around them.
- **Not in it:** showing vehicles or the delay history, which is phase 6. A history of vehicle positions would be about 27 million rows a week, and the statistics of phase 6 don't need it.

### Phase 6: Live map + analytics

- **Data:** the worker already fills `realtime.vehicle_positions_latest` and `realtime.delay_history` (2.1). Headway and bunching need something new.
- **Hub:** SignalR `/hubs/live` with groups per route or bounding box. It pushes vehicle positions, active alerts and analytics: delay by route, on-time %, and headway/bunching.
- **Frontend:** a Leaflet vehicle layer. Alerts are already on the plan card. When a leg's delay exceeds its slack, show a "replan" prompt.
- **Replay mode:** a dev mode that replays recorded feeds, so the map is demoable offline.
- **Done when:** the replay drives moving vehicles and live analytics in the UI with no network.

### Phase 7: AI layer

- **Interfaces:** `IConstraintParser` and `IPlanExplainer` on `Microsoft.Extensions.AI` `IChatClient`. Ollama is the default; it is configurable, and can be turned off.
- **Parsing:** use structured output, validated against the contract DTOs. On any failure or timeout, fall back to the rule-based parser, which is ported from `lib/parser.ts` along with its tests and also parses "for N minutes".
- **Explanations:** grounded strictly in the computed plan and live alerts. The LLM never invents times, stops or routes. The template explainer is the fallback.
- **Frontend:** proxy `/api/parse` and `/api/explain` to the backend. Delete `lib/parser.ts` once the C# port passes its tests.
- **Done when:** tests pass with a fake `IChatClient`, and the app works with Ollama on and off.

### Phase 8: Polish + deploy

- **Dependencies:** upgrade the vulnerable npm packages (2.3).
- **Containers:** production-ready images and configuration (compose is for local development only).
- **Operations:** structured logging and rate limiting on public endpoints.
- **README:** a full rewrite that describes only what exists, with setup for zero keys.
- **Deployment:** choose a free-tier target with the user. Don't pick one unilaterally.

---

## 9. Open questions (ask the user; don't decide silently)

- **Personalization:** it is left out of planning (phase 4). Should the browser's mode weights be sent with the plan request later, stored server-side (needs identity), or dropped?
- **Deployment:** which target and budget for phase 8?

---

## 10. Session checklist for agents

1. **Orient:** read this file and check `git status` / `git log -5`. Confirm the phase you're in from section 8 and section 2.
2. **Baseline:** run the relevant tests *before* changing anything, so pre-existing failures aren't attributed to you.
3. **Scope:** stay inside the current phase. If you find a bug outside it, note it in section 2.3 instead of fixing it opportunistically, unless it blocks you.
4. **Contract:** keep it stable (section 4). If you must change it, change the frontend, fixtures and both test suites together.
5. **Finish:** update section 2 (and section 7 if commands changed) of this file. Report what is verified versus untested, including any skipped steps or failing tests with their output.
