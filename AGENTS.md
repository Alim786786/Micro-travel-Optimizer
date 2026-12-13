# AGENTS.md

Guidance for AI coding sessions working in this repo. Read all of it before changing anything. If what you find in the code contradicts this file, trust the code, fix this file in the same session, and say so in your summary.

Last full audit: 2026-12-11, at commit `d6c9550`. Updated 2026-12-12 at the end of phase 1. File paths under `app/`, `components/`, `lib/` and `types/` are relative to `web/`.

---

## 1. Goal

Turn this hackathon prototype ("Micro-Commute Optimizer") into a **real-time, transit-aware, multi-stop trip planner for Toronto**.

- **Frontend:** the existing Next.js 14 + TypeScript app stays as the UI, in `web/`.
- **Backend (new):** a C# / .NET 10 service under `server/` becomes the core (scaffold only so far):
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
  app/api/plan/route.ts      POST {constraints} -> PlanWithAlternatives
  app/api/explain/route.ts   POST {plan, constraints} -> {explanation} (template text)
  components/                ChatBox, StopsEditor, PreferenceToggles, PlanCard, MapView,
                             TelemetryDemo, PersonalizationPanel
  lib/schema.ts              zod schemas = THE API CONTRACT (see section 4)
  lib/optimize/plan.ts       planRoute(): geocode -> straight-line matrix -> greedy x3
  lib/optimize/greedy.ts     greedyOptimize()
  lib/optimize/twoOpt.ts     twoOptImprovement() (broken, never called; see 2.3)
  lib/optimize/matrix.ts     haversine travel-time estimates
  lib/geocoding.ts           hardcoded Toronto keyword lookup (no network)
  lib/routing/{index,ors}.ts RoutingProvider impl (not used by the planner)
  lib/replicate.ts           rule-based parser (used) + Replicate explainPlan (unused)
  lib/scoring.ts             personalization hook + PreferenceScorer
  lib/personalization/       localStorage telemetry + Laplace-smoothed mode weights
  lib/__tests__/             core tests (parse, plan, optimize)
  types/planner.d.ts         RoutingProvider, PreferenceWeights, etc.
server/                      .NET 10 solution (see 3.1)
docker-compose.yml           db, api, worker, web without Aspire
.github/workflows/ci.yml     build + test for server/ and web/
```

The git repo root is this folder (`Micro-travel-Optimizer/`). The parent folder `micro-commute/` contains only this folder.

**What the backend does today:** `GET /health` (includes a database check), `GET /alive`, `GET /api/version`, and one migration that enables PostGIS. There are no tables. `Commute.Core` is empty, and `Commute.Worker` runs no jobs. **The frontend doesn't call the backend**: all planning still happens in the Next.js route handlers.

### 2.2 What actually happens when you click "Plan My Day"

1. `/api/parse` runs the regex parser in `lib/replicate.ts` (`parseConstraints`). It **does not call Replicate or any LLM.** It understands only a narrow set of phrasings ("from X at …", "pick up … at X around …", "then X for …", "home near X by …"). Every stop gets `service_min: 20`; "for N minutes" is not parsed.
2. `/api/plan` calls `planRoute()` in `lib/optimize/plan.ts`:
   - Geocodes each stop with `GeocodingService`, which matches keywords from a hardcoded Toronto list. **Any unknown place is silently placed in downtown Toronto (43.6532, -79.3832).**
   - Builds a travel-time matrix from straight-line distance (`matrix.ts`): distance × 1.3 detour factor ÷ speed (drive 30 km/h, walk 5 km/h, **transit 20 km/h + 5 min wait**). **There is no real transit data anywhere.**
   - Runs `greedyOptimize` three times: the main plan, a "faster" plan (all legs forced to drive) and a "cheaper" plan (all legs forced to transit).
   - **2-opt is never called.**
3. `/api/explain` returns a fixed template string (`generateFallbackExplanation`). `explainPlan` in `lib/replicate.ts` (Replicate/Mistral) is imported but never called. A `Replicate` client is still constructed when the module loads.
4. `MapView` **geocodes every stop again in the browser** with the same keyword list. It draws straight lines between markers in *input* order, then adds any plan stops not already shown. The line does not follow the optimized order and does not use the coordinates the planner used.

> Note: an earlier description of this repo said `/api/plan` returns hardcoded 30/20-minute legs (`createFallbackPlan`, `createFasterPlan`) and that `buildTravelMatrix` was never called. That was true before commit `d6c9550` (2026-12-11), which deleted that code and wired `greedyOptimize` + `buildStraightLineMatrix` into `/api/plan`. The ORS provider in `lib/routing/` is still not used by the planner.

### 2.3 Known bugs and gaps (fix as part of the roadmap; don't port them to C#)

- **2-opt is broken.** `twoOptSwap` reverses legs by swapping `from`/`to` and `depart_time`/`arrive_time` without recomputing travel times. That can produce `arrive < depart`. It only compares the sum of leg minutes, which a reversal never changes, so in practice it never applies a swap. It ignores time windows and `is_final`.
- **Greedy**
  - `visited` is keyed by `stop.name`, so stops with duplicate names collide.
  - The matrix is keyed by the `"lat,lon"` string, so stops with identical coordinates collide.
  - With no `origin`, the first time-windowed stop becomes the start but is not marked visited. It can then be "visited" again with a 0-minute leg.
  - `currentTime` defaults to 00:00 when `start_after` is missing.
  - `transferPenalty` is added per transit leg, not per transfer.
- **Times** are `"HH:MM"` strings with no date or timezone. `formatTime` can emit `"24:10"`. `StopsEditor` writes whatever the user types (e.g. `"2:40 PM"`) back into `arrive_window`, which makes `parseTime` return `NaN`.
- **Preferences are ignored.** `minimizeTransfers`, `minimizeCost`, `avoidHighways` and `modePriority` are parsed and editable but never read by the optimizer. "Prefer subway" changes nothing; the main plan usually picks driving.
- **Personalization is a no-op in planning.** `applyPersonalization` runs on the server inside `/api/plan`, where there is no `localStorage`, so the weights are always neutral (1.0). The short-walk toggle and telemetry never affect a plan. `PreferenceScorer.updateFromUserChoice` is never called.
- **Personalization weights look inverted.** `applyPersonalization` multiplies a leg's score by a *higher* weight for preferred modes, but greedy picks the *lowest* score. It has no effect while the weights are always neutral; fix it before making personalization work.
- **Short-walk preference needs telemetry.** `computeModeWeights` returns neutral weights early when there is no telemetry, before it applies the short-walk preference. The test for it is marked `it.fails` in `model-shortwalk.test.ts`; turn it back into `it` when you fix this.
- **Log noise:** `getPrefStats` in `store.ts` has no `typeof window` guard, so every `/api/plan` request logs `localStorage is not defined` many times on the server. The result is still correct (neutral weights).
- **Unused dependency:** `replicate` (imported but its calls are dead).
- **Vulnerable npm packages:** `npm audit` reports known issues, including a critical one in `next` 14.0.0 (a fix is available within 14.2.x). Not addressed yet; do it before any deployment.
- **Leaked token in git history:** commits `5851ec8` and `c7da5b8` contain a `REPLICATE_API_TOKEN` and are on `origin/main`. Treat it as compromised; the user has been told to revoke it.

### 2.4 Test baseline (2026-12-12, end of phase 1)

- **`web/`:** `npx tsc --noEmit` and `npm run lint` are clean. `npm test`: **64/64 pass**, counting one `it.fails` test that documents the short-walk bug in 2.3. `npm run build` succeeds.
- **`server/`:** `dotnet build -c Release` has 0 warnings. `dotnet test -c Release`: **4/4 pass**; 2 of them start a real PostGIS container.
- **Both ways of running the stack** were started and checked: Aspire and `docker compose`.
- **The GitHub Actions workflow** passes `actionlint`, and its commands pass locally. It has not run on GitHub yet, because nothing has been pushed.

### 2.5 README accuracy

Much of `README.md` is not true today:

- "Production Ready" badge, "95%+ code coverage", "1000+ concurrent users", "70% fewer API calls via caching"
- drag-and-drop editing, edge runtime
- Replicate "AI-powered" parsing and explanations (both are rule-based today)
- `CONTRIBUTING.md` and `LICENSE` (neither file exists)
- personalization that "affects planning immediately"

The **"🚀 Running locally" and "🎬 Demo" sections are accurate.** Phase 1 also removed the Mapbox, setup-script and environment-variable claims. See the rule in section 5: the rest must be brought in line with reality, and phase 8 does the full rewrite.

### 2.6 Dev machine notes (as of 2026-12-12)

Node v24, .NET SDK 10.0.405 and Docker Desktop are installed. The integration tests, Aspire and compose all need Docker to be running.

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
   ├─ Transit      GTFS import (Npgsql COPY) → PostGIS; in-memory RAPTOR timetable per service date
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
  src/Commute.AppHost/         .NET Aspire: PostGIS, API, worker, Next.js app
  src/Commute.ServiceDefaults/ OpenTelemetry, health checks, resilience
  src/Commute.Api/             minimal API endpoint groups; later SignalR hubs
  src/Commute.Worker/          BackgroundService host; later GTFS import and GTFS-RT polling
  src/Commute.Core/            domain types, optimizer, RAPTOR, interfaces (no I/O)
  src/Commute.Infrastructure/  EF Core DbContext + migrations; later geocoding, ORS, GTFS and LLM clients
  tests/Commute.Tests/         xUnit v3 unit tests + Testcontainers integration tests
                               (integration tests have the trait Category=Integration)
contracts/fixtures/            (planned) shared request/response JSON used by BOTH vitest and xUnit
```

`Core` depends on nothing else. `Infrastructure` depends on `Core`. `Api` and `Worker` depend on `Core`, `Infrastructure` and `ServiceDefaults`. Keep the optimizer and RAPTOR free of EF and HTTP so they can be unit-tested with in-memory data.

**Migrations** run at startup only when `Database:MigrateOnStartup` is true: that's the default in Development, and compose sets it.

### 3.2 Frontend ↔ backend wiring

- Move one endpoint at a time. When the backend serves an endpoint, replace the body of the matching `app/api/*/route.ts` with a thin proxy to `process.env.BACKEND_URL`. Keep the TS implementation only until the C# port passes the ported tests, then delete it in the same PR as the proxy switch. This keeps REST same-origin and avoids CORS.
- SignalR connects from the browser directly to the backend (`NEXT_PUBLIC_BACKEND_URL`). The backend allows only the configured frontend origin.
- Map markers and polylines must come from **coordinates and geometry returned by the backend**, never from geocoding again in the browser.

---

## 4. API contract (preserve it)

Source of truth: [lib/schema.ts](web/lib/schema.ts) (zod) and [types/planner.d.ts](web/types/planner.d.ts). The frontend depends on these shapes:

- `POST /api/parse` `{ text }` → `{ constraints: Constraint }`
- `POST /api/plan` `{ constraints: Constraint }` → `PlanWithAlternatives` = `{ plan, alternatives: { faster?, cheaper? }, feasibility_notes? }`
- `POST /api/explain` `{ plan, constraints }` → `{ explanation: string }`
- Errors: HTTP 400/500 with `{ error: string }`.

Gotchas for the C# DTOs:

- **The JSON casing is mixed.** Most fields are snake_case (`start_after`, `must_end_by`, `arrive_window`, `service_min`, `is_final`, `depart_time`, `arrive_time`, `total_minutes`, `feasibility_notes`), but `Preferences` fields are camelCase (`modePriority`, `minimizeTransfers`, `minimizeCost`, `avoidHighways`). **Don't set a global naming policy.** Put `[JsonPropertyName]` on every property and test round-trips against `contracts/fixtures/`.
- zod `.nullable().optional()` means the field may be **missing or `null`**. Accept both.
- `arrive_window` is a 2-element JSON array of `"HH:MM"` strings. `mode`/`by` ∈ `"transit" | "drive" | "walk"`. `priority` ∈ 1..3 (1 = most important).
- Times are local wall-clock `"HH:MM"` with no date. The backend treats them as **today in `America/Toronto`** and must handle GTFS times past 24:00 internally. Never emit `"24:xx"`.
- Legs carry `from`/`to` `StopRef`s with `lat`/`lon`. The backend must always fill these in, because the map depends on them.

Changing the contract:

- Adding optional response fields is non-breaking (the frontend doesn't validate responses). Still add them to `lib/schema.ts`.
- Renaming or removing fields, or adding required request fields (e.g. a service `date`), is a breaking change. Only do it when a feature needs it, and update `lib/schema.ts`, the affected components and the fixtures **in the same session**.
- `GET /api/config` was never part of the contract. Phase 1 deleted it because it sent API keys to the browser.

---

## 5. Constraints (non-negotiable)

1. **No paid APIs.**
   - **Map tiles:** OpenStreetMap via Leaflet, with attribution shown. Follow the OSM tile usage policy (no bulk or prefetch).
   - **Geocoding:** match TTC stop names first (GTFS `stops` in PostGIS). Then try **Nominatim**, which must be cached (persist results), globally rate-limited to **at most 1 request per second**, and sent with a real identifying `User-Agent` (app name + contact from config, never a personal email hardcoded in source). If both fail, return an explicit "couldn't locate X" feasibility note. **Never silently default to downtown.**
   - **Walk/drive times:** use the OpenRouteService free tier only if `ORS_API_KEY` is set. Otherwise use haversine estimates (the current constants in `lib/optimize/matrix.ts` are the starting point). ORS has daily and per-minute quotas, so cache results and prefer its matrix endpoint for N×N.
   - **LLM:** `Microsoft.Extensions.AI` `IChatClient`, with **Ollama by default** (configurable model and endpoint). The rule-based parser and template explainer are **always available**, used when the LLM is off, times out or returns invalid output.
   - **Removed:** Mapbox is gone (phase 1). The `replicate` package goes in phase 7. Don't add new usages of either.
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
- **RAPTOR:** runs on in-memory arrays built per service date, never on per-query database round-trips.
- **Async and configuration:** async all the way down, pass `CancellationToken` everywhere, `IOptions<T>` for configuration, `IHttpClientFactory` for HTTP, `TimeProvider` for anything time-dependent (so tests can control "now").
- **Tests:** xUnit. Unit tests for the optimizer, RAPTOR (hand-built tiny networks with known answers) and parsers. Integration tests with **Testcontainers** against a real PostGIS image. Use a small fixture GTFS feed checked into the tests, never the full TTC feed. Fake `IChatClient`, `IGeocoder` and HTTP handlers. No test may hit the real internet.

### Frontend (Next.js)

- **Contract:** keep `lib/schema.ts` as the frontend's copy of the contract.
- **Before you finish:** run `npx tsc --noEmit`, `npm test` and `npm run lint` in `web/`.
- **New UI:** Leaflet / react-leaflet, Tailwind. SignalR client is `@microsoft/signalr`.

### Commits

- **Small, focused commits**, one logical change each, with a conventional prefix (`feat:`, `fix:`, `test:`, `docs:`, `chore:`, `refactor:`). The build and tests must pass at every commit.
- **Commit and push only when the user asks.** Don't commit straight to `main`. Phase 1 is on `phase-1-scaffold`, branched from `heavy-updates`.

---

## 7. Commands

```bash
# Whole stack (repo root, Docker running)
dotnet run --project server/src/Commute.AppHost   # web :3000, API :5154, dashboard :15065
docker compose up --build                         # web :3000, API :8080 (no .NET needed)

# Frontend (from web/)
npm install
npm run dev                        # http://localhost:3000
npx tsc --noEmit
npm test                           # everything, once (npm run test:watch to watch)
npm run lint
npm run build

# Backend (from server/, so global.json applies)
dotnet build
dotnet test                        # needs Docker running for the integration tests
dotnet tool restore
dotnet ef migrations add <Name> --project src/Commute.Infrastructure --output-dir Persistence/Migrations
```

Update this section whenever a command changes.

---

## 8. Roadmap

Do phases in order. Each phase ends with a green build and tests, an updated section 2 ("Current state") in this file, and README changes limited to what now really works.

### Phase 1: Scaffold (done 2026-12-12)

- **Delivered:** the `web/` + `server/` split, the .NET 10 solution in section 3.1, `/health`, `/api/version`, the PostGIS migration, Testcontainers tests, compose, CI, and the removal of Mapbox, `/api/config` and the scratch files. See 2.4 for what was verified.
- **Moved to phase 4:** the C# contract DTOs and `contracts/fixtures/`, which weren't part of the phase 1 request. Nothing needs them until the backend serves `/api/plan`.

### Phase 2: GTFS import

- **Feed:** download the TTC static GTFS feed. Keep its URL in configuration, taken from the City of Toronto Open Data portal. Don't hardcode guessed URLs.
- **Loading:** parse `agency`, `routes`, `trips`, `stops`, `stop_times`, `calendar`, `calendar_dates`, `shapes`, and `transfers` if present. Bulk-load with COPY into versioned tables (a `feed_id` per import). Make re-imports idempotent.
- **Spatial:** stop geometry as `Point(4326)` with GiST indexes. Precompute walking footpaths between stops within a configurable radius using `ST_DWithin`.
- **Entry point:** run the import from a CLI command or an admin-only endpoint.
- **Done when:** an integration test imports the fixture feed, and nearest-stop queries return correct results.

### Phase 3: RAPTOR router

- **Timetable:** for a service date, built from the database (calendar + exceptions). Group trips into RAPTOR routes by **identical stop sequence**, not GTFS `route_id`.
- **Algorithm:** RAPTOR with footpath relaxation, earliest arrival, and a Pareto front on (arrival, transfers) with a configurable maximum number of rounds. Access and egress walking go from arbitrary coordinates to nearby stops.
- **Output:** itineraries with walk and ride legs (route short name, headsign, board and alight stops, times, shape geometry).
- **Debug endpoint:** `POST /api/transit/route`.
- **Done when:** unit tests on hand-built networks pass, the fixture-feed integration test passes, and query latency on the full TTC feed is measured and recorded in this file.

### Phase 4: Real planner

- **Contract:** C# DTOs matching `web/lib/schema.ts`, plus `contracts/fixtures/*.json` round-trip tests in both xUnit and vitest.
- **Optimizer:** port greedy + 2-opt to C# over `ITravelTimeProvider`, which is **time-dependent** (transit cost depends on departure time). Transit uses RAPTOR; walk and drive use ORS if a key is set, otherwise haversine.
- **2-opt:** rewrite it as an *order-level* move that re-simulates the whole schedule (windows, service times, `is_final`, deadline).
- **Behaviour:**
  - fix the bugs in section 2.3
  - honour `modePriority`, `minimizeTransfers` and `minimizeCost`
  - make the "faster" and "cheaper" alternatives meaningful (real fares and transfers, not forced modes)
- **Geocoding:** the `IGeocoder` chain from section 5.
- **Tests:** port the 22 core TS tests as the xUnit acceptance baseline, using corrected behaviour where 2.3 says the TS was wrong.
- **Frontend:**
  - switch `/api/plan` to proxy to the backend
  - make `MapView` render backend coordinates and leg geometry in plan order
  - delete the keyword geocoder from the frontend
- **Done when:** the README demo text gives real TTC legs with zero API keys (GTFS imported), and the alternatives differ for real reasons.

### Phase 5: Realtime ingestion

- **Polling:** a `BackgroundService` polls TTC GTFS-Realtime TripUpdates, VehiclePositions and Alerts. Bindings are generated from the official `gtfs-realtime.proto`. Feed URLs and the poll interval live in configuration. Use backoff and detect stale data.
- **Applying delays:** keep the latest snapshot in memory and apply TripUpdate delays as an overlay on the RAPTOR timetable. Legs are marked live or scheduled.
- **Storage:** append observations to Postgres for analytics, with a retention policy.
- **Fallback:** if the feed is unavailable, use scheduled times and add a note.
- **Done when:** an integration test with a recorded protobuf fixture changes a route's arrival time.

### Phase 6: Live map + analytics

- **Hub:** SignalR `/hubs/live` with groups per route or bounding box. It pushes vehicle positions, active alerts and analytics: delay by route, on-time %, and headway/bunching.
- **Frontend:** a Leaflet vehicle layer and alert badges on affected plan legs. When a leg's delay exceeds its slack, show a "replan" prompt.
- **Replay mode:** a dev mode that replays recorded feeds, so the map is demoable offline.
- **Done when:** the replay drives moving vehicles and live analytics in the UI with no network.

### Phase 7: AI layer

- **Interfaces:** `IConstraintParser` and `IPlanExplainer` on `Microsoft.Extensions.AI` `IChatClient`. Ollama is the default; it is configurable, and can be turned off.
- **Parsing:** use structured output, validated against the contract DTOs. On any failure or timeout, fall back to the rule-based parser, which is ported from `lib/replicate.ts` along with its tests and also parses "for N minutes".
- **Explanations:** grounded strictly in the computed plan and live alerts. The LLM never invents times, stops or routes. The template explainer is the fallback.
- **Frontend:** proxy `/api/parse` and `/api/explain` to the backend. Delete `lib/replicate.ts`'s Replicate code and the `replicate` dependency.
- **Done when:** tests pass with a fake `IChatClient`, and the app works with Ollama on and off.

### Phase 8: Polish + deploy

- **Dependencies:** upgrade the vulnerable npm packages (2.3) and remove dead code (`lib/routing/`, `lib/geocoding.ts` once unused).
- **Containers:** production-ready images and configuration (compose is for local development only).
- **Operations:** structured logging and rate limiting on public endpoints.
- **README:** a full rewrite that describes only what exists, with setup for zero keys.
- **Deployment:** choose a free-tier target with the user. Don't pick one unilaterally.

---

## 9. Open questions (ask the user; don't decide silently)

- **Personalization:** the mode weights live in browser `localStorage` but planning runs on the server. Should they be sent with the plan request (a contract change), stored server-side (needs identity), or dropped?
- **Service date:** should requests carry an explicit date (a contract change), or is "today in Toronto" enough?
- **Drive mode:** how much effort should go into drive mode versus focusing on transit + walk?
- **Deployment:** which target and budget for phase 8?

---

## 10. Session checklist for agents

1. **Orient:** read this file and check `git status` / `git log -5`. Confirm the phase you're in from section 8 and section 2.
2. **Baseline:** run the relevant tests *before* changing anything, so pre-existing failures aren't attributed to you.
3. **Scope:** stay inside the current phase. If you find a bug outside it, note it in section 2.3 instead of fixing it opportunistically, unless it blocks you.
4. **Contract:** keep it stable (section 4). If you must change it, change the frontend, fixtures and both test suites together.
5. **Finish:** update section 2 (and section 7 if commands changed) of this file. Report what is verified versus untested, including any skipped steps or failing tests with their output.
