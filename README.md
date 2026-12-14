# Ad Video Search Tool

Search the public ad libraries by keyword and download the ads you find. One .NET 10 API with an
Angular 20 front end, for media buyers who need to see what competitors are running and keep the
creative on disk.

A search returns ad cards from three sources in one shape: the Google Ads Transparency Center, the
Meta Ad Library and the TikTok Creative Center. The cards carry the ten PRD 5.3 filters and
multi-select. A download lands as a file and is deleted once it is delivered; a selection of three
or more becomes one streamed zip. Accounts, per-user quotas and terms acceptance sit in front of
every search and every download.

The front door is a public landing page at `/`, in English, Arabic and Spanish. Arabic lays the page
out right to left rather than translating into a left-to-right box, and the theme follows the
system's dark or light setting until a visitor picks one. The tool itself lives behind it at `/app`.

This page is the way into the project: how to run it, how the code is arranged, what is checked and
what is not there yet. The sections after it are the engineering record, written milestone by
milestone against the technical design (v1.0, 13 December 2026).

## Run it

Two ways in, both supported and both checked. Docker brings up the whole stack in one command; or
run the API, the screen and a database directly on your machine.

The database engine is a setting, not a build. **SQL Server is the default**, Postgres is equally
supported, and one key chooses between them:

| Setting | Values |
| --- | --- |
| `Database:Provider` | `SqlServer` (default) or `Postgres` |

Each engine has its own migration set, kept in a folder of its own inside Infrastructure and bound to
that engine's own context type, and the API applies the one the setting names when it starts.

### Secrets

Nothing secret lives in the repository. `secrets.example.json` at the root is the shape: every
setting a run needs, with the values left empty. In Visual Studio, right-click the API project and
pick **Manage User Secrets**, then paste that file in and fill it. From a terminal, `dotnet
user-secrets set "Accounts:IpHashPepper" "..." --project src/AdVideoSearch.Api` writes the same file.
Outside development the same names come from the environment, which is how the container is given
them.

The check says what is present and what is missing, by name, and never prints a value:

```bash
dotnet run --project src/AdVideoSearch.Api -- --check-secrets
```

It exits 1 when a required setting is missing, so it works in a pipeline as well as by hand.

### With Docker

```bash
docker compose up --build
```

Then open <http://localhost:8080>. The landing page is at `/`, the tool at `/app`, and `/api` is
proxied to the API container so the browser sees a single origin and the session cookie needs no
CORS.

That stack is SQL Server, the API and the screen behind nginx. For Postgres instead, one override
file, same commands:

```bash
docker compose -f docker-compose.yml -f docker-compose.postgres.yml up --build
```

The compose file is a local run, not a deployment: the API runs in `Development` so the session
cookie is not `Secure` over plain http on localhost, and every credential in it is a throwaway local
one. The production topology is written at deploy time.

One gap, stated rather than hidden: **Meta searches need the browser host, and the browser host is
not in either stack.** It owns a real Chrome process, which needs a Chrome-capable image and the
host's `Browser:Channel` set to the browser that image carries. Google and TikTok work from the
stack as it is; a Meta search returns the source's own "unavailable" state until the host is added.

### Without Docker, on Windows (SQL Server LocalDB)

Three things to install, each with its own check. You need no database server: LocalDB is a file-backed
SQL Server that runs as your user.

1. **.NET 10 SDK** from <https://dotnet.microsoft.com/download/dotnet/10.0>. Take the SDK, not just
   the runtime. Check with `dotnet --version`: `10.0.4xx` or higher is right (`global.json` pins
   10.0.405 and allows a newer patch).
2. **Node 22 LTS or newer** from <https://nodejs.org/en/download>. Check with `node --version`. The
   Angular 20 toolchain accepts `^20.19`, `^22.12` and anything from 24 up.
3. **SQL Server Express LocalDB** from
   <https://learn.microsoft.com/en-us/sql/database-engine/configure-windows/sql-server-express-localdb>.
   It comes with the SQL Server Express installer (choose LocalDB) and with Visual Studio. Check with
   `sqllocaldb info`: `MSSQLLocalDB` should be listed.

Then, in PowerShell, from the repository root:

```powershell
sqllocaldb start MSSQLLocalDB

$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:ASPNETCORE_URLS = "http://127.0.0.1:5210"
$env:Database__Provider = "SqlServer"
$env:ConnectionStrings__Accounts = "Server=(localdb)\MSSQLLocalDB;Database=advideosearch;Trusted_Connection=True;TrustServerCertificate=True"

dotnet run --project src/AdVideoSearch.Api
```

In a second PowerShell window, from the repository root:

```powershell
cd frontend
npm ci
npm start
```

Then open <http://localhost:4200>.

There is no migrate step and no database to create by hand. The API creates the database if it is
missing and applies that engine's migrations before it answers its first request, then seeds the
roles, the free plan and any missing subscriptions. `ASPNETCORE_ENVIRONMENT=Development` matters: it
is what supplies the terms documents, the development pepper, and a cookie that is not `Secure` over
plain http on localhost.

The connection string above is the one to use. If you would rather point at a full SQL Server, change
`Server=` and the credentials and keep everything else.

### Without Docker, on Linux or macOS (Postgres)

The same steps, with Postgres as the engine. Install the .NET 10 SDK and Node as above, then
PostgreSQL 16 or newer from <https://www.postgresql.org/download/>. Create the role and the database
once:

```bash
sudo -u postgres psql -c "CREATE ROLE advideosearch LOGIN PASSWORD 'local-development-only' CREATEDB;"
sudo -u postgres psql -c "CREATE DATABASE advideosearch OWNER advideosearch;"
```

`CREATEDB` is for the test suite, which creates databases of its own. Then:

```bash
export ASPNETCORE_ENVIRONMENT=Development
export ASPNETCORE_URLS=http://127.0.0.1:5210
export Database__Provider=Postgres
export ConnectionStrings__Accounts="Host=127.0.0.1;Port=5432;Database=advideosearch;Username=advideosearch;Password=local-development-only"

dotnet run --project src/AdVideoSearch.Api
```

and in a second terminal `cd frontend && npm ci && npm start`, then open <http://localhost:4200>.

### What running it this way was checked against

The Linux steps above were run as written, with no Docker involved: PostgreSQL 17.12 running directly
on the machine, the API up on `127.0.0.1:5210` about five seconds after `dotnet run`, the dev server
on 4200 about six seconds after `npm start`. The screen served its page, `/api/accounts/terms/current`
answered 200 through the dev server's proxy, a registration through the proxy returned 201, sign-in
returned 200, and `/api/accounts/me` returned 200 with the session cookie the browser would hold.

The Windows steps are the same code path with a different connection string, and the SQL Server path
they use runs in CI on every push, along with the Postgres one: both engines run the whole suite.

## What works today

| Area | State |
| --- | --- |
| Landing page | `/`, three languages, real right-to-left for Arabic, system-driven dark and light with a visitor override. Static copy, no data behind it. |
| Google Ads Transparency Center | Keyword search, cards, video download through the relay. Runs offline against responses captured from the live site. |
| Meta Ad Library | Keyword search behind a real browser: the site answers a plain HTTP client with a 403 and a JavaScript challenge, so a separate browser host renders the page. The one-page cap is declared in the capability map rather than hidden. |
| TikTok Creative Center | Keyword search and a real 720p mp4 download, with the request signature read from the site's own bundle and re-extracted when it rotates. |
| Search screen | Angular 20 at `/app`: the cards, the ten filters, multi-select, the download queue and the per-source states. |
| Batch download | Three or more ads become one queue and one zip, streamed entry by entry, with pause, resume, cancel and a per-entry retry unit. |
| Accounts | Registration, sign-in, sign-out, ASP.NET Core Identity password hashing, lockout after five wrong passwords, administrator suspend. |
| Quotas | Server-enforced, from the account's plan: the free plan gives 20 searches an hour, 40 a day, 30 downloads a day, one search and two downloads at a time. A refusal is a 429 with a sentence, not an empty result. |
| Terms | Acceptance recorded with the document version and a timestamp. A version change puts every account back through the gate. |
| Plans and subscriptions | A plan is a row an administrator writes at runtime, with its limits and its translations. An account is on exactly one subscription, and the quota gate reads its caps from that plan. `Plans:Free` seeds the first plan once; after that the database row is the truth. |
| Two database engines | SQL Server by default, Postgres by one setting. Each has its own migration set in its own assembly, and the whole test suite runs on both. |
| Tests | 312: 311 .NET (67 against a real database, 4 opt-in live smoke tests) and 1 example in the screen. The database tests run on whichever engine `ADVIDEOSEARCH_TEST_PROVIDER` names. |

## Not here yet

- **The screen has no test coverage.** What exists is scaffolding: a Karma runner wired into CI and
  one example test that proves it runs. It is there so the structure is sound and obvious, not to
  suggest the screen is covered.
- Meta in Docker, as described above: the browser host is not part of the compose stack.
- **No screen for plans or the administrator surface, and no payment provider.** The plan domain,
  its API and its tests are here; buying does not exist, and nothing renders a plan to a visitor.
- No shared cache and no download buckets (the design's politeness milestone), no status page and no
  source health history (M7).
- The terms documents point at `example.invalid`. The name, version and URL are configuration, so
  publishing real documents is a settings change.
- No mail transport, so email confirmation is implemented and off.
- No NuGet licence audit: the free tool that does it could not run in the environment this was built
  in, so licences are gated for npm production dependencies and not for NuGet. See Checks below.

## How the code is arranged

Four layers, two hosts and one Angular app. There is one project per layer, and inside a layer the
responsibility is the folder: the namespace matches the folder, and a test says so. The dependency
rules are data rather than convention:
`tests/AdVideoSearch.Tests.Architecture/TestSupport/DesignDependencyRules.cs` is the single statement of
what each project may reference, two tests check it, one against the project files and one against
the compiled assemblies, and `LayeringTests.cs` states the same rules again against the assemblies
themselves.

| Project | Role |
| --- | --- |
| `src/AdVideoSearch.Domain` | The rules and nothing else: `Ads/` the cards, the capability map and the filters, `Sources/` the source identity and its rate profile, `Jobs/` the batch and download state machines, `Accounts/` and `Billing/` the quota, plan and subscription rules. References nothing. |
| `src/AdVideoSearch.Application` | The use cases and the ports they need: `Search/`, `Accounts/`, `Billing/`, `Ports/` (the adapter contract, the fetcher contract and the types they exchange) and `Common/`. References Domain only. |
| `src/AdVideoSearch.Infrastructure` | Every technology the product uses, one folder per responsibility: `Accounts/` (Identity and EF Core, and nowhere else), `Search/` (the HTTP fetcher and the cache), `Browser/` (the Playwright driver, the pool, the session and process lifecycle, the resource blocking, the RSS watchdog and the challenge handling), `Relay/` (the temporary file a download passes through, its sweeper and the streaming zip), `Sources/` (the Google, Meta and TikTok adapters, one folder each) and `Migrations/` (one migration set per engine, `Postgres/` and `SqlServer/`, each bound to that engine's own context type so neither can be applied to the wrong database). |
| `src/AdVideoSearch.Api` | The composition root and the routes. |
| `src/AdVideoSearch.BrowserHost` | The loopback worker process that owns Chrome: `POST /sessions`, `POST /sessions/{id}/fetch`, `DELETE /sessions/{id}`, `GET /pool`. |
| `frontend/` | The Angular 20 screen: the landing page, the tool, the three languages and the theme. |
| `tests/` | One project per concern: `Unit`, `Sources`, `Relay`, `Integration`, `Architecture`, and `Support`, the fakes the other test projects share. `tests/Fixtures/` holds the captured responses they read. |

## Configuration

Settings live in `src/AdVideoSearch.Api/appsettings.json`, with `appsettings.Development.json` overriding
the local ones. The settings that change behaviour:

| Setting | Meaning |
| --- | --- |
| `Database:Provider` | `SqlServer` (default) or `Postgres`. Chooses the engine and, with it, which migration set the API applies. |
| `ConnectionStrings:Accounts` | The database for accounts, sessions and usage counters, in that engine's own format. |
| `Accounts:IpHashPepper` | Pepper for the address hash recorded with a terms acceptance. Empty in the repo; production refuses to start without it. |
| `Accounts:AdministratorEmails` | Who is an administrator. There is no self-serve route to the admin surface. |
| `Accounts:CookieDays` | Session cookie lifetime, 30 days by default. |
| `Accounts:RequireConfirmedEmail` | Implemented and off, because no mail transport ships here. |
| `Accounts:Terms` | The published documents, their versions and their links. |
| `Plans:Free`, `Plans:FreePlanCode`, `Plans:SupportedLanguages` | The free plan seeded once at startup, the code it takes, and the languages a plan can be described in. The counters are on that plan now, not in settings: after the first start the database row is the truth, so changing these numbers is an administrator's edit rather than a deploy. |
| `Search:ConcurrentSearches`, `Search:ConcurrentDownloads` | The per-user in-flight caps, which are the same for every plan. |
| `Search:NewAccountRampDays` | How long a new account runs at half its plan's counters. |
| `Relay:TempRoot`, `Relay:MaxAgeMinutes`, `Relay:GlobalMaxBytes` | Where a download waits, for how long, and the ceiling across all users. |
| `Sources:Meta:BrowserHostBaseAddress` | Where the API finds the browser host. |

Each milestone section below carries the full table for the settings it introduced.

## Checks

Every check runs in `.github/workflows/ci.yml` on stock GitHub-hosted runners, and every tool is free
for a public repository. The table separates what can fail the run from what only reports, because a
check nobody can fail is a check nobody reads.

| Check | Effect | What it covers |
| --- | --- | --- |
| `dotnet format --verify-no-changes` | **gates** | Formatting. Two whitespace faults in the tree failed it the first time it ran, and were fixed. |
| `dotnet build` | **gates** | Analyzer findings, because `TreatWarningsAsErrors` is on, and vulnerable NuGet packages through `NuGetAudit`. |
| `dotnet test`, SQL Server | **gates** | 311 tests against a `mssql/server:2022` service container, including the architecture tests that enforce the dependency rules. |
| `dotnet test`, Postgres | **gates** | The same suite, the same tests, against a `postgres:18` service container. Two jobs rather than one, so neither engine rots. |
| `dotnet list package --vulnerable` | **gates** | Known-vulnerable NuGet packages, including transitive ones, named in the log. |
| `dotnet-coverage` | advises | Line coverage, uploaded as an artifact. No baseline exists, so there is nothing honest to gate against yet. |
| `npm audit --omit=dev` | **gates** | Advisories in dependencies that ship to a browser. |
| `npm audit` (full) | advises | The build toolchain's own advisories: 19 today, 18 moderate and 1 high in `tar` through the Angular CLI. Clearing them needs a breaking upgrade, so they are printed on every run rather than hidden. |
| `license-checker-rseidelsohn` | **gates** | Copyleft (GPL, AGPL, LGPL) in production npm dependencies. |
| `npm run build` | **gates** | The Angular production build. |
| `npm run test:ci` | **gates** | The screen's one example test, headless Chrome. |
| gitleaks | **gates** | Committed secrets. `.gitleaks.toml` allowlists exactly one rule on two paths: `generic-api-key` under `tests/Fixtures/` (2 MB of captured third-party HTML) and under `tests/` (constants like `DefaultPassword`). A provider token or a private key still fails there, which was tested by planting one. |
| hadolint | **gates** | Both Dockerfiles, at warning level. Its info rules are style notes. |
| trivy (filesystem) | **gates** | Known vulnerabilities, secrets and Docker/compose misconfiguration at HIGH and CRITICAL. |
| trivy (API image) | **gates** | The same, on the image that would ship, ignoring findings with no fix available. |
| `docker compose up` and a smoke test | **gates** | That the one command in this README actually works: the landing page is served, the open terms route answers through the proxy (which means the API migrated and seeded), and an anonymous search is refused with 401. |
| CodeQL, C# and TypeScript | advises | Static analysis, uploaded to the repository's Security tab. CodeQL reports rather than fails. |
| NuGet licence audit | not wired | The free tool for it (`dotnet-project-licenses`) would not start in the environment this was built in, and a licence gate that cannot run is worse than none. Stated here so it is not mistaken for covered. |

## Build and test

```bash
dotnet build AdVideoSearch.slnx
dotnet test AdVideoSearch.slnx           # the 55 account tests need Postgres, see the M6 section
cd frontend && npm ci && npm run build && npm run test:ci
```

The test runner is Microsoft.Testing.Platform, opted into through `global.json`.

## M7: plans, subscriptions and the administrator surface

The product is going to be sold, so the paid model is in the code before anything is charged. A
plan is a row an administrator writes at runtime; an account is on exactly one subscription; and
what the quota gate enforces comes from the plan that subscription names rather than from a setting.
No payment provider is integrated and no paid dependency was added: what exists is the seam one
would plug into.

### The plan catalogue

| Route | What it does |
| --- | --- |
| `GET /api/admin/plans` | Every plan, active and inactive, with every translation. |
| `POST /api/admin/plans` | Creates one. A code already in use is a 409, not a second row. |
| `GET /api/admin/plans/{id}` | One plan. |
| `PUT /api/admin/plans/{id}` | Edits one. A member the request leaves out keeps its current value. |
| `GET /api/admin/plans/{id}/events` | What changed, by whom, when, and which fields moved. |

A plan carries a code, a price, a currency, an interval (`Month` or `Year`), the three counters it
grants, an ordering, an active flag, and a name and description **per language**. The product ships
in Arabic, English and Spanish, so the text a buyer reads is a row per language rather than a column
that would have to be migrated to add a fourth.

The **code** is the stable machine key: lowercase letters, digits and hyphens, unique, and immutable
once the plan exists. A display name may change; a code a client holds may not.

The three counters are **searches per hour, searches per day and downloads per day**. Concurrency is
not a plan's to sell: one search and two downloads in flight is the rule that protects the sources
from one user's burst, and it is the same for every plan.

### Subscriptions

| Route | What it does |
| --- | --- |
| `GET /api/accounts/subscription` | The account's plan in its own language, its subscription, and the limits in force. |
| `POST /api/admin/accounts/{id}/plan` | Puts an account on a plan, with the period it covers. |
| `POST /api/admin/accounts/{id}/plan/cancel` | Ends it now. |
| `GET /api/admin/accounts/{id}` | That account's subscription and every fact behind it. |
| `GET /api/admin/accounts/overview` | Every account with its plan, its status and what it has used. |

An account has **one** subscription, enforced by a unique index rather than by a rule the application
hopes it kept. It names the plan, its status (`Active`, `Lapsed`, `Cancelled`), the period it covers
and, once a provider exists, that provider's reference. A free plan's period has no end.

**What happens when a subscription lapses** is one rule in one place (`EffectivePlanRule`): the
account falls back to the free plan and keeps working at the free limits. It is not locked out, and
it is not left with no allowance. A cancelled subscription, one whose period has not started, and an
account with no subscription at all resolve the same way, and the reason travels with the answer so
a screen can say which it was. A lapse is recorded as a fact the first time a read observes it,
rather than recomputed on every request.

### Every change is a fact

`subscription_events` is append-only: the account, what changed (`PlanAssigned`, `PlanChanged`,
`Renewed`, `Lapsed`, `Cancelled`), from which plan to which, who did it, from where (`Admin`,
`System`, `PaymentProvider`), when, and any note or external reference. `plan_events` records the
catalogue the same way, with the fields that moved.

`ISubscriptionChangeSink` is the seam a payment provider plugs into. A provider's report becomes the
same kind of fact as an administrator's, written by the same code, so adding one later is a new
caller rather than a new history. Nothing calls it yet; a test drives it to prove the ledger stays
one ledger.

### The error contract

Every refusal and every error is an RFC 7807 problem document with the same shape, produced in one
place (`Problems`) rather than built per endpoint:

```json
{
  "type": "https://advideosearch.invalid/problems/quota.searches_per_hour",
  "title": "Allowance used up",
  "status": 429,
  "detail": "You have used all 2 searches for this hour. The next one unlocks in 43 minutes.",
  "code": "quota.searches_per_hour",
  "values": { "limit": "SearchesPerHour", "cap": 2, "retryAfterSeconds": 2580, "window": "hour" },
  "traceId": "00-..."
}
```

`code` and `values` are the contract: the client builds the sentence in the reader's language from
them. `detail` is an English explanation for logs and curl and is **not** meant to be rendered.
`title` is the short category of the code. Every code is a constant in `ErrorCodes`, so a key is
never assembled by joining strings at the call site.

The codes, by area:

| Area | Codes |
| --- | --- |
| Session | `auth.not_signed_in`, `account.suspended`, `account.forbidden` |
| Registration and sign-in | `account.credentials_invalid`, `account.locked_out`, `account.email_not_confirmed`, `account.email_taken`, `account.weak_password`, `account.invalid_email`, `account.self_suspension`, `account.not_found`, `confirmation.invalid` |
| Terms | `terms.acceptance_required`, `terms.not_accepted`, `terms.unknown_document`, `terms.stale_version` |
| Search validation | `search.invalid`, with a per-field code in `values.fields` (`search.keyword.invalid`, `search.country.required`, `search.country.unknown`, `search.to.future`, `search.from.after_to`, `search.results_per_source.range`) |
| Allowance | `quota.searches_per_hour`, `quota.searches_per_day`, `quota.downloads_per_day`, `quota.concurrent_searches`, `quota.concurrent_downloads` |
| Downloads and batches | `download.not_available`, `download.capacity_full`, `download.not_found`, `batch.not_found`, `batch.empty`, `batch.too_many_items`, `batch.not_pausable`, `batch.not_resumable`, `batch.nothing_to_stream`, `batch.already_downloading`, `thumbnail.not_found` |
| Plans and subscriptions | `plan.not_found`, `plan.code_taken`, `plan.invalid`, `plan.code_immutable`, `plan.free_plan_required`, `plan.free_plan_price`, `subscription.plan_inactive`, `subscription.invalid_period`, `subscription.not_found` |

`values` carries what a message needs rather than what the server happened to have: a quota refusal
names the limit, the cap, the seconds until it renews and, for a batch, how many were asked for and
how many are left; a terms refusal names the documents still owed with their versions and links; a
plan refusal names the field and the reason.

### Defaults chosen where the design did not decide

1. **The counters moved out of configuration and into the plan.** `Search:SearchesPerHour`,
   `SearchesPerDay` and `DownloadsPerDay` are gone. `Plans:Free` seeds the free plan once, on a
   database that has none, with the numbers this product shipped with; after that the row is the
   truth, so changing the setting changes nothing an account is held to. A database from before
   plans is backfilled at startup: every account without a subscription gets the free one, which is
   exactly where it already was.
2. **The ramp applies to the free plan only.** The design halves the counters for a new account's
   first week. Halving what a paid plan grants would be charging for less than the plan says, and a
   paid subscription is itself evidence that someone is not an anonymous bulk client.
3. **A plan's code is immutable.** It is the key a client may hold, so renaming is a new plan.
4. **The free plan cannot be deactivated or priced.** It is the fallback every account without a
   paid plan resolves to; switching it off would leave those accounts with no allowance at all. Its
   counters can still be edited, and the edit reaches the gate on the next request.
5. **Deactivating a plan does not evict its subscribers.** It stops new assignments; an account
   already on it keeps it until its period ends.
6. **A paid plan assigned without an end gets one interval.** A period is never open-ended.
7. **Cancelling ends the period now** rather than at the end of the month: the account keeps working
   on the free plan from that moment.
8. **Nothing is cached.** The plan in force is read on every quota check, which is what makes an
   administrator's edit take effect on the account's next request rather than after a restart.
9. **Translations are replaced whole on an edit**, so a language an administrator removed
   disappears instead of lingering as text nobody asked for. A plan that is missing a supported
   language reports it in `missingLanguages` rather than showing a blank name.
10. **The admin list is two routes.** `GET /api/admin/accounts` keeps its original shape (the
    accounts and their status); `GET /api/admin/accounts/overview` adds the plan and the usage, so
    nothing that already read the first one had to change.

### What this milestone does not do

- **No payment provider.** No checkout, no webhook, no invoice, no proration, no refunds. The seam
  is the sink above and the `PaymentProvider` source in the ledger.
- **No screen.** The Angular app does not have an admin page or a plan page yet; the API is complete
  and every route it needs exists.
- **No proration or scheduling.** A plan change is immediate and whole.
- **No per-plan source access.** Every plan reaches every source; only the counters differ.

### Running the plan tests

The plan tests are integration tests and need Postgres, like the rest of the account suite. Each
test factory gets its own database, copied from one migrated template, because a factory seeds the
free plan from its own configuration:

```bash
# SQL Server, the default engine
ADVIDEOSEARCH_TEST_PROVIDER=SqlServer \
ADVIDEOSEARCH_TEST_DB="Server=127.0.0.1,1433;Database=master;User Id=sa;Password=Local-dev-only-2026;TrustServerCertificate=True" \
  dotnet test tests/AdVideoSearch.Tests.Integration

# or the same tests on Postgres
ADVIDEOSEARCH_TEST_PROVIDER=Postgres \
ADVIDEOSEARCH_TEST_DB="Host=127.0.0.1;Port=5432;Database=postgres;Username=advideosearch;Password=local-development-only" \
  dotnet test tests/AdVideoSearch.Tests.Integration
```

`PlanAdminTests` is the one that matters: it defines a plan as an administrator, puts an account on
it, and asserts that the gate refuses at the plan's number; edits the plan and asserts the gate
follows; lets a period run out and asserts the fallback; and checks that a member is refused every
admin route.

## M5: batch download, the streamed zip, and pause/resume

A selection of three or more ads becomes one batch and one archive. The batch is an ordered queue
of items; `GET /api/batches/{id}/zip` walks it and writes a zip straight into the response, one
entry at a time. Each item is fetched into its own temporary file, copied into the archive in 64 KB
chunks, and deleted the moment that entry is written, so the archive is never assembled in memory
and never written to our disk (design 8.5).

| Route | What it does |
| --- | --- |
| `POST /api/batches` | Creates the queue in the order the items were given. Above `Relay:MaxBatchItems` (20) it refuses with a sentence rather than truncating. |
| `GET /api/batches/{id}` | The queue with per-item progress: the relay's own byte count, the expected size, the state, and the entry name once it is written. |
| `POST /api/batches/{id}/pause` | Parks the batch. Nothing is deleted and nothing is delivered. |
| `POST /api/batches/{id}/resume` | Continues at the item it stopped on. |
| `DELETE /api/batches/{id}` | Cancels. Cancel is a deletion trigger, not a pause. |
| `GET /api/batches/{id}/zip` | Streams the archive. This is what drives the queue, because design 8.5 makes the client's read the transfer. |

### Pause, resume, and what the hour ceiling does to a paused batch

A pause keeps the batch's place and its bytes. The item in flight is parked in `Paused` with its
partial file on disk and its byte count recorded, so a resume continues that same item from that
same byte with a `Range` request, when the media descriptor says the platform supports one. A
platform that does not support ranges gets no `Range` header, and the file is restarted from zero
instead of being appended to, because a full body appended to a partial file is a corrupt video.

The pause does not stop the clock. **A paused batch still holds its temporary file, so the
60-minute ceiling still applies to it**: the sweeper deletes it like any other expired file, the
item lands in `Expired`, and the audit records it. A resume after that restarts the item from zero
and says so (`restartedFromZero` on the item), because resume never pretends the bytes are still
there. A batch paused for longer than the ceiling therefore costs the bytes it had and nothing
else.

### A retried archive, and what its resume unit is

A zip cannot be resumed once bytes have reached the browser (design 8.5), so a failed archive is
retried as a whole and the retry is a new archive. **Its resume unit is the entry**: an item already
delivered in an earlier attempt is not fetched again, everything else is, and the manifest names the
attempt that delivered each file (`delivered_attempt` in the CSV, `deliveredAttempt` in the JSON).
The two archives can be read together as one folder.

An archive the reader abandons goes `Abandoned` and keeps every item's place; every file the batch
still held is deleted with the `Abandoned` reason, so a retry starts from the entry that never
arrived rather than from a stale file.

### The queue state machine, and the race M1 left open

`JobState` now has `Ready` (transfer finished, file held only for the archive), `Paused`, and
`Expired`, and `JobStateMachine` in `AdVideoSearch.Domain` is the single statement of which state may
follow which. `DownloadJob.State` has a private setter: every change goes through
`DownloadJobStore`, which asks the machine, and `StateTransitionRuleTests` fails the build if any
other type applies a state change.

That is the fix for the race M1 recorded. In M1 the sweeper deleted the file at the hour ceiling and
set the job `Failed`, and the transfer still running afterwards wrote `Done` over it, so a file that
had been deleted could be reported as delivered. Now the transition is the decision: the sweeper
settles the job `Expired` and deletes in one step under the store's lock, the transfer that loses
that race is refused, writes no state, and publishes no completion, and the refusal is recorded in
`DownloadJobStore.Refusals`. `Expired`, `Cancelled`, `Abandoned` and `Failed` are terminal, so `Done`
cannot follow any of them. `StateRaceTests` reproduces the exact sequence and races a real transfer
against a real sweep twenty times.

### The screen side of a batch

The queue panel is the batch's face. Three selected ads or more become one batch and one archive;
one or two keep the single-file path, because an archive of one is a worse download than the file.

| The panel shows | Where it comes from |
| --- | --- |
| A state badge (running, paused, complete) and `n of m written` with the bytes | `GET /api/batches/{id}` polled every 350 ms |
| One row per item: waiting, a percentage, `ready to write`, written, paused, no file, failed | the item's own job state, never a guess |
| Pause, Resume, Cancel | `POST .../pause`, `POST .../resume`, `DELETE .../{id}` |
| The archive's own line: streaming with the bytes received, saved with its size, stopped after the bytes it got | the app reads `GET /api/batches/{id}/zip` itself, because that read is what drives the queue |

Two sentences are on screen rather than in a README, because they change what a user should do:

- **A paused batch**: the item in flight keeps its place and its partial file, and the 60-minute
  ceiling still applies to that file. Resume within the hour and it continues from its own bytes;
  resume after it and the unfinished items start again from zero, and the row says
  "Started from zero" when that happens.
- **A retried archive** is a new archive. The entries already written are skipped, the rest are
  fetched again, and the manifest names the attempt that delivered each file. The panel only offers
  that link when the archive stopped or was refused, because a `Completed` batch has nothing left
  to stream and the route says so. When the archive is in hand, "Save it again" writes the bytes the
  browser already received instead of asking the API for a second one.

Resume does not open a second archive request: the first one is parked on the server and keeps
streaming when the batch is released, so asking again would be refused as "already downloading".

### What M5 changed in M1's code, and why

1. **`JobSettlement`** is now the one place a job ends: it applies the state and, for the triggers
   that delete, deletes and audits in the same step. The relay, the sweeper and the cancel route all
   go through it; none of them writes a state or deletes a file directly.
2. **`DownloadJob.SupportsRange`** comes from the media descriptor, so a resume asks for a range only
   where the platform honours one.
3. **A server-driven transfer beats `LastClientReadAt` as it writes.** Without that, a batch item
   that took longer than the abandonment window looked abandoned to the sweeper even though it was
   progressing.
4. **The byte caps count live files only.** `BytesFor` used to sum every job ever created, so a user's
   lifetime total drifted to the per-user cap and blocked a user with nothing on disk. That also
   changes `Disk_pressure_is_bounded`: it now asserts the cap while the file exists and that a
   deleted file releases its bytes, which is what lets one user run a batch larger than their cap.
5. **A restart is complete once it has written the whole body.** The old code returned "restarted"
   after truncating and re-downloading in full, which needed a second Range request to finish; on a
   source without range support that second request truncated the file again and the item could
   never complete.

### In the browser

Three or more selected cards become a batch and the browser is handed the archive link, so the
download is the browser's own and the relay streams it. The queue panel keeps the per-item bars it
already had, gains a `paused` row state, and shows Pause, Resume and Cancel while a batch is open;
the pause note says that the paused item keeps its partial file and that the hour limit still
applies to it. One or two selected cards still download as single files, because an archive of one
is a worse download than the file itself.

### Two things the design says that this batch does not do

- **The archive has no length.** Entries are written as they complete, so the response is chunked and
  a browser cannot show a percentage for the archive itself. Per-item progress comes from the status
  route, which is what the queue panel already reads.
- **`AllowSynchronousIO` is on for the archive route.** `ZipArchive` writes its central directory
  synchronously when it is disposed, and the alternative is buffering the archive, which design 8.5
  forbids.

## M4: the search interface

The Angular app in `frontend/` is the product now, not a shell. It talks to the API this tree already
had, and to four routes that M4 added because the screen needed them.

| What the buyer sees | Where it comes from |
| --- | --- |
| Keyword, country, one run window in the header, platform toggles that say whether a source covers the chosen country | `POST /api/search`; the toggles and their sentences come from `GET /api/sources` |
| Four numbers first: ads fetched, downloadable, shown after filters, and Meta's own count with "one page only" | the `SearchOutcome` totals plus the Meta capability's `supportsPaging = false` |
| One card per ad, fields rendered from the capability map | `AdCardDto`; a field a source never carries reads "No duration on Meta", one it carries sometimes reads "No duration on this ad" |
| The ten PRD 5.3 filters, each tagged "with search" or "after fetch" | `frontend/src/app/core/filters.ts`, rendered from a definition array |
| Multi-select, per-item progress, queue panel, batch summary | `POST /api/downloads` then a streaming `GET`, with `GET /api/downloads/{id}/{token}/status` polled for the relay's byte count |
| Thumbnails | `GET /api/thumb`, a host-allowlisted proxy, so the browser never contacts a platform CDN (PRD 5.2, 5.5) |

### What M4 changed in the API, and why

1. **The card carries the fields the screen shows.** `AdCardDto` gained `durationSeconds`,
   `languageCode` and `bodyText`. Without duration the duration filter could not exist for TikTok.
2. **The download route works for a browser.** M1 implemented the relay as "fetch in the
   background, delete at completion", which made `GET` answer 410 by the time a client asked.
   Design 8.3 describes the other shape, and that is what is built now: `POST` prepares a job, the
   client's `GET` runs the transfer and receives the bytes as they arrive, and the file is still
   deleted before the job is `Done`, so criterion 1 holds on this path too.
3. **A status route** (`/status`) reports `bytesWritten`, `bytesExpected` and the job state, which
   is what the queue panel's progress bar reads.
4. **The image proxy.** `/api/thumb` refuses any host that is not in a source's own
   `ThumbnailHostSuffixes`, which lives in that adapter's endpoints class, so the design's "one
   place per provider for its hosts" rule still holds and the proxy is not an open proxy.
5. **The chip count is the window the grid shows.** `Returned` used to be counted before the date
   window was applied, so a source that returned four records and kept three read as four cards.

### Two things the design promised that this API cannot do yet

- **No streamed search.** The design has `search.started` / `source.page` / `source.state` events
  so the first card appears in about 3.5 seconds. `POST /api/search` answers once, when the
  slowest source settles, so the grid appears whole and the screen shows a live elapsed counter
  meanwhile. The progressive grid needs the events endpoint.
- **No server-side filter service.** There is no filter endpoint, so the ten filters run in the
  browser over the fetched window. Each one is labelled "after fetch" and the count line says a
  filter narrows that window and cannot widen it. A filter that a source cannot answer at all
  (language, tags) is shown disabled with its reason rather than silently ignored.

### Running the screen

```bash
# the browser host, then the API, then the app
dotnet run --project src/AdVideoSearch.BrowserHost
ASPNETCORE_URLS=http://127.0.0.1:5210 dotnet run --project src/AdVideoSearch.Api
cd frontend && npm install && npm start        # port 4200, /api proxied to 5210
```

`frontend/proxy.conf.json` points the dev server at port 5210. The first `npm install` is the only step
that needs the network; after that `npm start` and `npm run build` are offline.

## M2: the Meta source and the browser host

M2 adds the source the design calls the hardest one: Meta's Ad Library, which answers a plain HTTP
client with a 403 and a JavaScript challenge and only renders for a real browser. The browser lives
in its own process, the adapter asks it for a document, and the records are parsed out of that
document's relay JSON. Nothing beyond M2 is here: no TikTok, no batch download, no accounts.

| Path | What it is |
| --- | --- |
| `src/AdVideoSearch.Infrastructure/Browser` | The pool, the session and process lifecycle, the Playwright driver, the resource blocking, the challenge handling, the RSS watchdog, the lease registry, and the client the adapter uses to reach the host. |
| `src/AdVideoSearch.BrowserHost` | The worker process that owns Chrome: `POST /sessions` leases a session, `POST /sessions/{id}/fetch` returns one document's HTML, `DELETE /sessions/{id}` gives it back, `GET /pool` and `GET /health` report state. Loopback only. |
| `src/AdVideoSearch.Infrastructure/Sources/Meta` | `MetaEndpoints` (the only place the host name appears), the URL builder, the relay-JSON brace matcher and parser, the country/query echo reader, the card mapper, the media index and the adapter. |
| `tests/Fixtures/meta/ad-library/EG/` | The real 1.98 MB document, the real 481-byte 403 challenge, one real 969 KB mp4, and `capture.json` describing each. |

### The lifecycle the design specifies

| Wall | Where it is | Numbers |
| --- | --- | --- |
| Challenge handled once per session | `PlaywrightBrowserSession.FetchAsync` waits for the reload's 200 inside the challenge window; the session's cookies make the next search skip it | 8 s window, measured: second search skips the challenge |
| Page budget per session | `BrowserPool.EnsureSessionAsync` retires a session between searches | 20 searches or 10 minutes |
| Page budget per process | `BrowserPool.EnsureProcessAsync` retires the Chrome process between searches | 100 searches or 90 minutes |
| Memory watchdog | `MemoryWatchdog` samples its own RSS and raises once; the host drains, finishes the search in flight, exits with code 3 | 1.5 GB, sampled every 10 s |
| Clean shutdown | `BrowserHostLifetime.StopAsync` releases leases and closes the pool; `PlaywrightBrowserProcess.DisposeAsync` closes the browser and then kills the whole process tree by its profile path | `ChromeProcessGuard`, proved by a test |
| Two slots, then a queue | `BrowserPool` holds a two-slot semaphore and a free-slot queue; a search that cannot get a session inside the window gets `Busy`, never a third browser | 2 slots, 15 s lease window |

### Decision: one Chrome process per host, with two browser contexts

Accepted for M2. One host runs one Chrome process and hands out two sessions as two contexts on
it, rather than two Chrome processes with one context each.

The reason is the process budget. The design retires "the whole browser process" after 100 searches,
and that number only means something if a process serves more than one session; with one Chrome per
slot, the 100-search budget and the 20-search session budget would measure the same thing. The
cost is the one the design already names: two Chrome processes need roughly 1.6 GB, and one Chrome
process with two contexts needs roughly half that.

One implementation detail is forced by the driver rather than chosen: Playwright refuses
`--user-data-dir` as a launch argument, and only `LaunchPersistentContextAsync` lets us give Chrome
a profile directory of our own. Owning the profile is what makes shutdown able to find the whole
process tree, because every Chrome process for it carries that path in its command line. So the
process is launched as a persistent context that stays empty, and sessions are extra contexts on
the same browser.

### The one-page cap, stated plainly

A Meta search returns 24 to 30 records and no more: twelve measured pagination attempts, twelve
refusals with the platform's rate-limit error (code 1675004). The adapter declares
`SupportsPaging = false`, never sends a second request, and yields one page whose `TotalAvailable`
is the platform's own count, so the UI can say "30 of 296" instead of implying 30 is everything.
The document does advertise a next-page cursor; `HasMore` is still false, because a cursor that
cannot be followed is not a second page.

### What the measurements changed

1. **`images[].original_image_url` is not where the image is.** `snapshot.images` was empty on all
   30 records. Image URLs are on `snapshot.cards[].original_image_url` for the 3 DPA records, and a
   video ad's thumbnail is `snapshot.videos[].video_preview_image_url`. The parser reads all three.
2. **Video URLs are mostly not on `cards[]`.** 27 of 30 records carried the mp4 on
   `snapshot.videos[]`; only the 3 DPA records carried it on `cards[]`.
3. **`snapshot.body` is an object** (`{"text": ...}`), not a bare string. Both shapes are read.
4. **There is no per-ad endpoint.** Design 8.1 has `ResolveMediaAsync(AdRef)` resolve from an id;
   Meta's mp4 URL exists only inside a search document and is signed with an expiry. The adapter
   therefore remembers the links it just parsed for the design's own 600-second media TTL, and
   refuses an aged-out link with a sentence that says to search again. There is no "expired" fault
   in design 4.4, so that refusal travels as `NotSupported`, which the API already turns into a 409.
5. **`Engagement` and `Duration` are not parsed**, so the adapter declares both `NotAvailable`.
   The design's table says Meta engagement exists for EU records; that is a field M2 does not read.

### Running it

```bash
# the browser host (loopback, port 5199 by default)
dotnet run --project src/AdVideoSearch.BrowserHost

# the API, which finds the host at Sources:Meta:BrowserHostBaseAddress
dotnet run --project src/AdVideoSearch.Api
```

The suite needs no network and no browser: `dotnet test AdVideoSearch.slnx`. Two groups are opt-in:

```bash
# the real site, one search and one real mp4 through the relay
ADVIDEOSEARCH_LIVE_META=1 dotnet test tests/AdVideoSearch.Tests.Sources --filter-method "*MetaLiveSmokeTests*"

# the real site, through POST /api/search, with the browser host started by the test
ADVIDEOSEARCH_LIVE_META=1 dotnet test tests/AdVideoSearch.Tests.Integration --filter-method "*MetaLiveApiSearchTests*"
```

`tests/AdVideoSearch.Tests.Sources` also holds the browser tests that need no network: a local challenge
server that answers 403 with a measured-shape challenge and then the document, with a real headless
Chrome driving it. They cover the challenge being handled once per session, resource blocking that
keeps every record and keeps images and fonts off the wire, session retirement, the host's HTTP
endpoint, and the shutdown guarantee.

One note on that last test: this container does not reap exited processes, so dead Chrome children
sit in the process table as zombies. The guard matches command lines, which zombies do not have, so
it counts running processes only; the test asserts the host's profile has none after shutdown.

## What M1 does

| Path | What it is |
| --- | --- |
| `src/AdVideoSearch.Infrastructure/Sources/Google` | The adapter: `f.req` body builder, page-token pager, response parser, thumbnail-fragment reader, `GoogleEndpoints` constants and the measured geo criteria ids. |
| `src/AdVideoSearch.Application/Search` | The pipeline: validation, quota, cache with single-flight, fan-out with a per-source deadline, partial results, dedupe and ordering, and the outcome type that says what happened to each source. |
| `src/AdVideoSearch.Infrastructure/Relay` | The only code that touches the file system: the temp file, Range resume, the deletion triggers, the audit trail, the byte caps. |
| `src/AdVideoSearch.Infrastructure` | The shared upstream fetcher (token bucket, daily ceiling, per-source timeout) and the in-process search cache. |
| `src/AdVideoSearch.Api` | `POST /api/search`, `GET /api/sources`, and the download routes; readiness waits for the startup sweep. |
| `tests/Fixtures/` | Real captured responses, and one real thumbnail, with their capture notes. |

## What the measurements changed

Three facts the spike recorded did not survive the code. Each is asserted by a test, so the
next person meets the evidence rather than the claim.

1. **Google has no keyword search.** `adTextKeyword` and `candidateNameKeyword` return an
   empty response for every combination tried, and the site's own search box only searches
   advertisers and domains. A keyword resolves through `SearchSuggestions` to advertiser ids
   (or a domain), and the creatives are fetched for those.
2. **The served-date filter returns nothing.** Setting `servedDateLowerBound` or
   `servedDateUpperBound` produces zero records, and the site's own date filter reproduces it.
   The adapter declares `SupportsDateRangePush = false` and the pipeline applies the window as
   a post-filter.
3. **40 per page is the UI's page size, not the endpoint's cap.** Asking for 80 returned 76
   records in one response. The adapter still asks for 40, as the design says.

Google video ads have no file, only a JavaScript preview loader, so the source declares
`MediaAvailability.PreviewOnly`, `ResolveMediaAsync` raises `NotSupported`, and the API marks
every Google card `downloadable: false` with the sentence the UI shows.

## The ten deletion criteria

`tests/AdVideoSearch.Tests.Relay/DeletionCriteriaTests.cs` holds one test per criterion from PRD
11.8, named for it. The relay is the only assembly allowed to reference `System.IO.File`, and
`tests/AdVideoSearch.Tests.Architecture` proves that against the compiled IL of everything that
ships, so "one component creates temporary files, one component deletes them" is a checked
fact.


## M3: the TikTok source

M3 adds the third source, and the one with the strangest shape: the endpoint is a plain GET, but it
only answers when the request carries a signature computed from a salt that lives inside the site's
own JavaScript. The records are the best media of the three (a direct 720p mp4 with range support)
and the worst metadata (no run dates, no ad id, the advertiser name empty on most records).

| Path | What it is |
| --- | --- |
| `src/AdVideoSearch.Infrastructure/Sources/TikTok` | `TikTokEndpoints` (the only place the host and its parameters appear), the signature and its salt provider, the bundle and salt readers, the top-ads parser, the card mapper, the media index and the adapter. |
| `tests/Fixtures/tiktok/creative-center/` | Real captured answers with the request URL beside each body, the real 1.4 KB script excerpt that carries the salt, one real 728 KB 720p mp4, and `capture.json` describing every one. |

### The signature, and what happens when it stops working

The header is md5 over `salt-web-id-timestamp`, folded to sixteen hex characters, each the XOR of a
digest digit with the digit sixteen places after it. The path is **not** part of the signed
material, contrary to design 5.4 step 1: a signature over the three parts alone answers code 0.

The salt is configuration (`Sources:TikTok:Salt`), so a rotation is an appsettings or environment
change and not a code change. `TikTokSaltProvider` also reads the salt out of the site's `_app`
chunk with one named pattern, which is how the adapter follows a rotation without a deploy; the
value is cached in this process for an hour and never in a shared cache.

A refused signature is not a status code. The endpoint answers HTTP 200 with
`{"code":40101,"msg":"no permission"}`, so the adapter reads the body: it refreshes the salt once,
retries the same request once with the new salt, and if it is refused again it raises
`TikTokSignatureRejectedException` (`Changed` to the orchestrator, its own type for a test or an
operator) rather than returning an empty page. A test proves both halves: the refusal with no
repairable salt makes exactly one request and throws, and the refusal with a rotated salt in the
bundle retries once, signed with the new salt.

### The capability map, as declared

| Capability | Declared | Why |
| --- | --- | --- |
| Keyword | yes | The `keyword` parameter filters the list. |
| Country | yes, Saudi Arabia and United Arab Emirates | Design 4.3. Egypt is discussed below. |
| Date range push | no | The endpoint filters by a trailing `period` (7, 30 or 180 days), not by run dates, and a record has no dates to filter on. |
| Paging | yes, 20 records a page | Measured: `page` returns disjoint records, `has_more` and `total_count` are real, and `limit=25` is refused. Design 4.3 says "one list"; the measurement says otherwise. |
| Media | `DirectFile` | A signed 720p mp4, `video/mp4`, range-capable (206 with `Content-Range`). |
| `AdId` | `NotAvailable` | Design 4.2 and PRD 5.2: a Creative Center card keys on its media URL. |
| `FirstShown`, `LastShown`, `IsActive` | `NotAvailable` | The record carries no run dates and no active flag. |
| `Title` | `Sometimes` | Measured: 47 of 48 captured records carried one. |
| `ThumbnailUrl`, `Duration` | `Present` | Measured: 48 of 48. |
| `BodyText`, `LanguageCode`, `Countries`, `Engagement`, `CtaLabel`, `DestinationDomain` | `NotAvailable` | Not in the record. |

The internal key is the hash of the media URL, as design 4.2 says, and that key is stable within
one search and not across two: the signed mp4 URL's query rotates on every request, so the same ad
gets a different key on the next search. Nothing today depends on that stability, because no ad
record is stored, but a future dedupe across searches would have to hash the URL path or the `vid`
instead.

Two numbers deserve a note so nobody later reads them as missing. The endpoint does send `like`,
`ctr` and `cost` on every record; they are parsed onto `TikTokTopAd` and deliberately **not** put
on the card, because design 4.3 declares `Engagement` unavailable for this source and the card's
`EngagementRange` is a band rather than the single number the platform reports. `Duration` is the
other way round: it is parsed and it **is** carried on the card, because it is the one numeric field
the card has a home for.

### Rate limiting, now measured

Design 7.3 set one request a second for TikTok because no ceiling had been measured. It has now
been measured: at one request a second the endpoint starts answering
`{"code":40100,"msg":"too many requests"}` after 15 to 27 requests, so 40100 is the platform's
throttle and it maps to the `Throttled` fault, the same fault an HTTP 429 raises. The declared
bucket is therefore half that rate: 0.5 requests a second, burst 2, 4,000 requests a day. A
150-record search is eight pages, about twelve seconds here, still inside the twenty-second
per-source deadline.

### Egypt: the design claim that did not reproduce

Design 4.3 says the Creative Center covers Saudi Arabia and the UAE only, and section 6 names Egypt
as the standing example of a source dropped before the fan-out. The adapter is built that way, and a
test asserts that Egypt raises `NotSupported`. The measurement does not support the claim:
`country_code=EG` answers code 0 with real records (1 for `coffee`, 48 for an empty keyword), while
an invalid code answers code 0 with none, so the filter is applied rather than ignored. Whether
Egypt should be offered is a product decision, not an engineering one, so the declared coverage is
unchanged and the evidence sits in `tests/Fixtures/tiktok/creative-center/EG/`.

### Running the TikTok tests

```bash
# everything, offline, against the fixtures
dotnet test tests/AdVideoSearch.Tests.Sources

# the one test that touches the real platform: one real search, one real 720p mp4 through the
# relay, and the file's deletion
ADVIDEOSEARCH_LIVE_TIKTOK=1 dotnet test tests/AdVideoSearch.Tests.Sources --filter-method "*TikTokLiveSmokeTests*"
```

The live test asserts the card shape, the platform's own count, that the media descriptor is an
absolute `video/mp4`, that the downloaded file is a real mp4 by its `ftyp` box, that the temporary
directory is empty afterwards, and that the deletion was audited with the byte count.

## M6: accounts, quotas and the terms gate

M6 is the commercial surface: a real account behind every search, a server-side allowance in front
of every search and download, and a recorded agreement to the documents the product publishes.
Identity, the password hash and the lockout are ASP.NET Core Identity's, not this product's.

### The account

| Route | What it does |
| --- | --- |
| `POST /api/accounts/register` | Creates an account and signs it in. Refuses a weak password, a taken email, or terms that were not accepted at their current version. |
| `POST /api/accounts/sign-in` | Checks the password and issues the session. 401 for a wrong password or an unknown address (the same sentence for both), 423 when the account is locked, 403 when it is suspended. |
| `POST /api/accounts/sign-out` | Ends the session. |
| `GET /api/accounts/me` | The account, its usage against its limits, and what it has agreed to. |
| `GET /api/accounts/usage` | The usage meter on its own. |
| `GET /api/accounts/terms` | The current documents, the accepted versions and what is still owed. |
| `GET /api/accounts/terms/current` | The current documents only, open to anyone, so a sign-up screen can show what it asks a visitor to accept before there is a session. It never returns anyone's acceptances. |
| `POST /api/accounts/terms` | Accepts one document at the version the user was shown. A stale version is a 409 that names the current one. |
| `GET /api/accounts/confirm` | The confirmation link's landing route (see the defaults below). |
| `GET /api/admin/accounts` | Every account with its role and status. Administrators only. |
| `POST /api/admin/accounts/{id}/suspend` | Stops an account: its next request is a 403 with a sentence, and sign-in is refused. |
| `POST /api/admin/accounts/{id}/activate` | Reinstates it. |

The session is a cookie (`advideosearch.session`): HttpOnly, `SameSite=Strict`, `Secure` outside
development, sliding expiry of `Accounts:CookieDays` (30 by default). The account behind a cookie is
re-read on every request, so a suspension takes effect on the next request rather than at the next
cookie lifetime. The password hash is Identity's and never leaves `AdVideoSearch.Infrastructure`; the
policy is 12 characters with upper, lower and a digit, and five wrong passwords lock the account for
five minutes.

`role` is Identity's role table rather than a column on the user row, and administrators are named
by configuration (`Accounts:AdministratorEmails`), so there is no self-serve route to the admin
surface.

### The terms gate

Every search, download, batch and thumbnail requires the current version of every published
document. The refusal is a 403 that names only the documents still owed, with their versions and
links, and `POST /api/accounts/terms` is the way through it. An acceptance is a row with the
document, the version, the time and a peppered hash of the address it came from (never the address
itself). Registration records the acceptances in the same step that creates the account, so an
account cannot exist without the consent that justified it. When a version moves, every user is put
back through the gate on their next request instead of silently keeping the old consent.

### The limits, and where they are enforced

| Limit | Value | Refusal |
| --- | --- | --- |
| Searches per hour | 20 | 429, `Retry-After`, "used all 20 searches for this hour" |
| Searches per day | 40 | 429, "used all 40 searches for today" |
| Downloads per day | 30 | 429; a batch says how many it needs and how many are left |
| Concurrent searches | 1 | 429, "another search of yours is still running" |
| Concurrent downloads | 2 | 429, "you already have 2 downloads running" |

A new account gets half of the three counters for its first seven days
(`Search:NewAccountRampDays`); concurrency is already the floor and is not halved.

**M7 moved these numbers out of configuration.** The table above is the free plan's numbers:
`Plans:Free` seeds that plan once at startup, and from then on the plan row is what the gate reads.
`Search:NewAccountRampDays` stays a setting, because the ramp is about a new account rather than
about a plan.

Enforcement points, in the order a request meets them:

1. **The authorization policies.** `member` = signed in, active, terms accepted. A refusal is a
   sentence, not an empty body.
2. **`QuotaService.TryBeginSearchAsync`.** Takes the in-flight slot, then counts the hour and the
   day. Counted even when the answer comes from the cache, because the design's limit is a limit on
   searches rather than on misses.
3. **`QuotaService.TryReserveDownloadsAsync`.** A single download reserves one; a batch reserves one
   per item before the queue exists, so a twenty-item batch cannot start and then run out half way.
   A refused download refunds its reservation; cancelling a batch refunds the items that never
   started.
4. **`QuotaService.TryBeginDownloadTransfer`.** One archive or one file transfer holds one of the two
   download slots, released in the same `finally` that ends the transfer.

The counters live in `usage_counters`, one row per user, window and window start, and the check and
the increment are one statement:

```sql
INSERT INTO usage_counters (user_id, "window", window_start, searches, downloads)
VALUES (@user, @window, @start, 1, 0)
ON CONFLICT (user_id, "window", window_start)
DO UPDATE SET searches = usage_counters.searches + 1
WHERE usage_counters.searches < @cap
```

A statement that matches no row is a refusal, so two requests that arrive together cannot both read
19 and both write 20. The windows are UTC hours and UTC days: one clock for every user.

### What stops one user consuming the whole upstream allowance

Four things, and each one is enforced rather than declared:

- **The in-flight caps.** One search and two downloads per user, which is the design's PRD 10.2
  rule; a second search is refused while the first runs.
- **The windows.** Twenty an hour and forty a day per user, counted server-side.
- **The ramp.** Half of that for the first week, which is the cheapest defence against a fresh
  account being used as a bulk client.
- **The per-source daily ceiling.** Already in `HttpUpstreamFetcher` from M1: 4,000 / 8,000 / 4,000
  requests a day, the backstop that holds even if a user's limits are misconfigured.

Suspension is the fifth: an administrator can stop one account without touching anybody else's.

### Defaults chosen where the design did not decide

1. **Quota counters in Postgres, not Redis.** Design 9.2 puts them in `quota:{userId}:{window}`. This
   build has no Redis server, and the count has to be exact and survive a restart, so it is one
   table with a conditional upsert. The interface is the same either way.
2. **A cookie session, not `session:{id}` in Redis.** Design 9.2 asks for a server-side session. The
   platform's cookie authentication is the standard scheme, it is revocable by rejecting the
   principal, and the account is re-read on every request. A server-side session store adds a
   dependency without adding a guarantee here.
3. **Email confirmation is implemented but off** (`Accounts:RequireConfirmedEmail`, false in the
   shipped settings). The token flow, the route and the gate all exist and are tested both ways;
   what does not exist is a mail transport, so turning the gate on today would lock every new user
   out. `LoggingAccountMailer` writes the link to the log for local development, and a deployment
   that has SMTP registers its own `IAccountMailer` and flips the flag.
4. **Password policy: 12 characters, upper, lower, digit, four distinct.** Length is worth more than
   character classes, and a symbol rule mostly produces `!` at the end.
5. **Lockout: five attempts, five minutes.** Identity's defaults, kept.
6. **Terms acceptance is required at registration and at every gated route.** The alternative was to
   record consent lazily on first use, which leaves an account that used the product before it
   agreed to anything.
7. **Administrators are configuration, not a database flag someone can set.** The first admin is
   `Accounts:AdministratorEmails`, so no registration can promote itself.
8. **An administrator cannot suspend their own account.** The one account that can undo a
   suspension must not be the account that cannot sign in.
9. **The address hash is peppered, and production refuses to start without the pepper.** The hash is
   evidence that an acceptance happened, not a record of who was where; a bare SHA-256 of an IPv4
   address is reversible by enumeration.

### What did not survive from the design

- **Redis quota keys and the Redis session** (design 9.2), replaced as described above.
- **`users.role`** (design 9.1) is Identity's `user_roles` table. The design's other user columns are
  all present, and `email_verified_at` is a real column even while confirmation is off.
- **The Angular screen was not part of M6.** The M6 row has no screen in it, so the API shipped
  first and the screen followed: the sign-in and registration screens, the terms gate, the session
  interceptor and the quota refusals are in this tree and were driven against a live API.
- **The status page and source health history** from the M6 row are not here: they need the M7
  work underneath them.
- **`Accounts:Terms` points at `https://example.invalid/...`.** The documents themselves are a
  product artefact that does not exist yet; the name, version and URL are configuration, so
  publishing them is a settings change.

### Running the M6 tests

The account tests need Postgres (design 11.4). They create and migrate a database of their own,
`advideosearch_test`, from the connection string in `ADVIDEOSEARCH_TEST_DB`, which defaults to the compose
database:

```bash
# SQL Server, the default engine
ADVIDEOSEARCH_TEST_PROVIDER=SqlServer \
ADVIDEOSEARCH_TEST_DB="Server=127.0.0.1,1433;Database=master;User Id=sa;Password=Local-dev-only-2026;TrustServerCertificate=True" \
  dotnet test tests/AdVideoSearch.Tests.Integration

# or the same tests on Postgres
ADVIDEOSEARCH_TEST_PROVIDER=Postgres \
ADVIDEOSEARCH_TEST_DB="Host=127.0.0.1;Port=5432;Database=postgres;Username=advideosearch;Password=local-development-only" \
  dotnet test tests/AdVideoSearch.Tests.Integration
```

The design-time tools read `ADVIDEOSEARCH_DB` the same way:

```bash
ADVIDEOSEARCH_DB="Host=127.0.0.1;Port=5432;Database=advideosearch;Username=advideosearch;Password=local-development-only" \
  dotnet ef migrations add <Name> --project src/AdVideoSearch.Infrastructure --startup-project src/AdVideoSearch.Infrastructure --output-dir Accounts/Migrations
```
