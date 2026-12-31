# AGENTS.md

Guidance for AI coding agents working in this repository. Humans: see README.md.

## Project

Dispatch is an ASP.NET Core HTTP API on .NET 10 (minimal APIs), generated from the `ek-api`
template (Ekin 1.5.0, updated to 1.9.0 with `ek update`, then `ek update --set web=true`) with
these options:
- Authentication: a hosted OpenID Connect provider owns the accounts. The API only validates its
  access tokens (`Features/Auth/OidcSetup.cs`); the user id is the token's `sub`.
- Database: PostgreSQL 18 through EF Core and Npgsql (`src/Dispatch.Api/Data`).
- Jobs: Hangfire, stored in the database (`src/Dispatch.Api/Infrastructure/Jobs`).
- Worker: `src/Dispatch.Worker` runs the jobs; the API only queues them (`Jobs:RunServer` is off).
  The worker references the API project and registers the same services, so a job's dependencies
  must be registered in both `Program.cs` files.
- Cache: HybridCache with Redis (Valkey in compose) as the shared second level, plus output caching
  (`src/Dispatch.Api/Infrastructure/Caching`).
- Search: Meilisearch, fed from a search table through an outbox (`src/Dispatch.Api/Features/Search`).
- Geo: PostGIS geography points through NetTopologySuite, on the fleet's and parcels' tables.
- Messaging: Wolverine over RabbitMQ with the EF Core outbox and inbox (`src/Dispatch.Api/Infrastructure/Messaging`).
- gRPC: the drivers' position service from `src/Dispatch.Api/Features/Grpc/fleet.proto` on its own
  HTTP/2 port (8081), next to REST, with gRPC health checks.
- Kubernetes: the Helm chart in `deploy/helm/`; `scripts/kind-deploy.sh` installs it on a local kind
  cluster as CI does.
- Monitoring: Prometheus scrapes `/metrics` on port 9464; the `monitoring` compose profile adds
  Grafana, Tempo, Loki and alert rules (`monitoring/`).
- Local orchestration: .NET Aspire AppHost in `src/Dispatch.AppHost` (development only, never deployed).

It is an example app: courier dispatch for a small delivery company (`docs/needs.md` says what it
must do). Shops book parcels, dispatchers give them to drivers, drivers report where they are, and
recipients follow their parcel on a map. Business code is in two modules, `Fleet` (depots,
dispatchers, drivers, positions) and `Parcels` (shops, parcels, their timeline). The web app in
`web/` (React, Vite, TypeScript, Leaflet) builds into the API's `wwwroot` folder (ignored by git),
which the API serves. `src/Dispatch.Api/Demo/` is demo-only machinery (a depot and accounts per
visitor) that a real deployment leaves off with `Demo:Enabled=false`; keep it out of the dispatch code.

## Commands

Run these before you say a change is done. All must pass.

```bash
dotnet build -warnaserror
dotnet format --verify-no-changes
dotnet test
```

Integration tests and how to write them: `tests/AGENTS.md`.
Changing an entity or adding a migration: `src/Dispatch.Api/Data/AGENTS.md`.

## Scoped guidance

Some folders have an AGENTS.md of their own with the rules for that area. Read it before you change
files there; it adds to this file and never relaxes it.

- `tests/AGENTS.md`: unit, integration, architecture and analyzer tests.
- `src/Dispatch.Api/Data/AGENTS.md`: entities, migrations and the migration bundle.
- `src/Modules/AGENTS.md`: module boundaries and adding a module.
- `deploy/AGENTS.md`: the Helm chart.
- `monitoring/AGENTS.md`: Prometheus, alerts and dashboards.

## Workflows

Step-by-step recipes for common changes, written for this project's options. Follow the one that
fits the task instead of improvising:

- `.ai/workflows/add-feature.md`: a new feature with endpoints, storage and tests.
- `.ai/workflows/add-migration.md`: a schema change that is safe to deploy.
- `.ai/workflows/review-change.md`: checking a change, yours or someone else's, before it merges.

## Layout and conventions

- Modular monolith: business code lives in modules under `src/Modules/<Module>/`, with `internal`
  types. A module never references another module or the host; it uses another module's
  `.Contracts` project only. Endpoints and platform setup stay in `Dispatch.Api`.
  `tests/Dispatch.ArchitectureTests` checks the boundaries. See `docs/architecture.md`.
- Routes are versioned with Asp.Versioning (`Infrastructure/ApiVersions.cs`): map new endpoints on a
  versioned group in `Program.cs`. Add a version only for a breaking change, and map only the
  endpoints that change to it with `MapToApiVersion`; see `docs/api.md`.
- Endpoints return `TypedResults`. Errors are ProblemDetails (`TypedResults.Problem`), never plain strings.
- Validate request contracts with DataAnnotations; the built-in validation runs them, but only on
  `public` types and JSON bodies: an `internal` record and a form (multipart) body are skipped
  without a warning. Check those by hand, and prove with a test that a bad value answers 400.
- App types are `internal`. Code that a library generates or finds by reflection sees only public
  types, so request and response contracts are `public`, and services stay internal.
  So are integration events and message handlers, which Wolverine compiles code against.
- Request contracts list only the fields a client may set. Never bind an entity directly.
- Settings are typed options classes with `ValidateOnStart`. No secrets in appsettings files.
- Use the injected `TimeProvider`, not `DateTime.Now`, so tests can control time (analyzer EK0001).
  Never block on a task (EK0002) or write `async void` (EK0003); see `docs/analyzers.md`.
- Integration events are public records published through `IDbContextOutbox` in the same
  transaction as the change; change them like an API (add fields, never rename or remove).
  Handlers must be safe to run twice. A handler is a public class whose name ends in `Handler` or
  `Consumer` (Wolverine finds no other), takes `IServiceScopeFactory` and resolves internal services
  in `MessageScope.RunAsync`. A saga takes its messages alone: never add a second handler of one of
  them (`AssertNoCombinedHandlers` fails startup). See `docs/messaging.md`.
- Repeating in-process work derives from `ScopedBackgroundLoop`; never start a raw `Task.Run` or
  timer. See `docs/background-work.md`.
- Slow work a request asks for goes into a job (`IJob<TArgs>`, queued with `IJobQueue`); scheduled
  work is an `IRecurringJob`. Job arguments are records of ids and values with arrays, never
  entities or services. Every job must be safe to run twice: wrap effects that must happen once
  in `JobIdempotency.RunOnceAsync` with a key for that piece of work.
- Work that only one instance may do at a time takes an `IDistributedLock` and skips when it is held.
- Never set `CreatedAt`, `UpdatedAt` or `DeletedAt` (or the `*By` fields) by hand, and never hard-delete
  a soft-deletable entity: `AuditableEntityInterceptor` does both on save. Seed data and imports that
  need past times save inside `RecordMetadata.AsOf(time)` instead. Mark a property that must not be
  kept in the history or exports (a secret's hash, a token) `[NotAudited]`. See `docs/database.md`.
- Queries go through EF Core. Hand-written SQL (Dapper) is only for a measured hot read path; follow
  `docs/dapper.md`, which keeps the soft-delete filter and parameters.
- Search reads only the search table, never the parcels table. Something new becomes searchable
  through a `SearchKinds` value and a case in `SearchIndexer`, which reacts to `AppEvents`.
  Parcels reach it from their integration events (`ParcelEventsHandler`), so a change made outside
  `ParcelService` is never found. Search queries always filter by depot (`organizationId`) and, for
  a shop, by shop (`ownerId`). See `docs/search.md`.
- Points are longitude (X) then latitude (Y) in SRID 4326: build them with `FleetStore.PointAt`,
  never by hand. Distances use `geography`, so they are metres. See `docs/geospatial.md`.
- Every change of a parcel goes through `ParcelService` (`Features/Parcels`): it checks the status
  with `ParcelRules`, the version for edit conflicts, saves and publishes the integration event in
  one transaction through the outbox, and removes the tracking page's cache entry. Endpoints, REST
  or gRPC, only turn its `ParcelResult` into an answer with `DispatchProblems`.
- Who someone is in the company comes from `Membership`, never from the token alone: the provider
  owns accounts, the company adds people by email, and an account links itself on its first
  sign-in with that email verified (`FleetStore`, `ParcelStore`). A caller with no place answers
  403 with `DispatchProblems.NotMember`.
- Positions come in through `POST /v1/driver/position` or the gRPC `Positions` service, both through
  `Positions.Check` and `FleetStore.ReportPositionAsync` (one UPDATE; a trail point only when the
  driver moved or time passed). Off shift a driver has no position, and nobody else sees one.
  Trails are kept `FleetLimits.TrailDays` days.
- Message handlers are public classes named `...Handler` (Wolverine finds no other name), take
  `IServiceScopeFactory` and resolve the internal services in `MessageScope.RunAsync`. A saga takes
  the messages it handles alone, so a message has exactly one handler (`AssertNoCombinedHandlers`
  fails startup otherwise); `PickupWatch` does the rest of what its four events mean.
- `fleet.proto` is a public contract: add fields with new numbers, never renumber or reuse one
  (mark removed ones `reserved`), and put a breaking change in a new package (`fleet.v2`). Map
  outcomes to gRPC status codes as `PositionsGrpcService` does. See `docs/grpc.md`.
- Exports go through `Spreadsheets` so formula cells are defused; PDFs through `PdfReports`.
  Check a document library's licence before adding or upgrading it. See `docs/documents.md`.
- Call other services only through a client registered with `AddOutboundClient`, naming the hosts
  it may call. Never `new HttpClient()`, and never follow redirects. See `docs/outbound-http.md`.
- Publish changes with `AppEvents.PublishAsync` after saving, with a type from `AppEventTypes`;
  real-time clients and webhook subscribers both get it from there.
  Where the change is saved through `IDbContextOutbox`, pass the outbox
  (`AppEvents.PublishAsync(outbox, event)` before `SaveChangesAndFlushMessagesAsync`), so the event
  commits with the change and survives a crash.
- The web app lives in `web/` (React, Vite, TypeScript, Leaflet) and builds into the API's `wwwroot` (ignored by
  git). It calls the API with relative paths from the same origin. Every path under `/v{n}`,
  `/health` and `/openapi` stays the API's (`SecurityHeaders.IsApi`): never let the page fallback
  answer an API path. Loosen the page's Content-Security-Policy one directive at a time. See
  `docs/web.md`.
- Notify users through `INotifier` with a type from `NotificationTypes`. Never call a push or SMS
  provider directly. See `docs/notifications.md`.
- Incoming webhooks are handled by an `IIncomingWebhookHandler` registered for their source, in the
  background, and must be safe to run twice. Never skip the signature check. See `docs/webhooks.md`.
- Read through `HybridCache` only where a slightly old value is fine, never before a write or a
  decision. Build keys from ids, remove the entry after every save that changes it, and check access
  on the cached value. Output caching is for same-for-everyone responses only. See `docs/caching.md`.
- Client-facing text in problem responses is English in code with a matching entry in
  `Resources/Messages.resx` and every `Messages.<language>.resx`; `MessagesTests` checks the keys.
  Never change the formatting culture per request, and compare identifiers ordinally. See
  `docs/localization.md`.
- Feature flags are named in `Infrastructure/FeatureFlags.cs` and read from `FeatureManagement`
  configuration; gate endpoints with `WithFeatureGate`. Remove a release flag once it is fully on.
  See `docs/feature-flags.md`.
- Log with `[LoggerMessage]` source-generated methods. Never log passwords, tokens, links with
  codes, connection strings or request bodies.
- The project's own namespaces are imported in `GlobalUsings.cs`, not in each file.
- Naming: PascalCase types and members, `I`-prefixed interfaces, camelCase locals and parameters,
  `_camelCase` private fields. No Async suffix rule.
- Packages: add versions to `Directory.Packages.props` only. Do not add packages that need a
  commercial licence (for example MediatR or AutoMapper).

## Security rules

- Every endpoint that touches user data requires authorization.
- Guard admin endpoints with `.RequirePermission(Permissions.X)`, never with role names. Roles map
  to permissions in `Features/Auth/Permissions.cs`; add a permission there for a new admin action.
- Endpoints an API key may call use a user-or-key policy (`services.AddUserOrKeyPolicy(name, scope)`,
  see `AddParcels`) with a scope from `ApiKeyScopes`. Only a shop's parcel endpoints take a key (its
  store books through it); dispatch, driver and admin endpoints stay user-only, so keys never manage
  keys or reach admin endpoints. Shared data guarded by a permission takes keys only with
  `AddUserOrKeyPolicy(name, scope, permission)`, which a key passes only when its owner holds the
  permission. Never write "the user has the permission, or the key has the scope": anyone can make a key.
- Another shop's parcel, another depot's parcel or driver, and another driver's stop answer 404, not
  403. The tracking page is anonymous: only the HMAC key in the link (`TrackingLinks`) opens it, a
  wrong code or key answers 404, and it never shows the recipient's phone or a driver's position
  before pickup.
- Webhook subscriptions belong to the account that made them, and get only events whose user is
  that account (a shop's parcels); only `Permissions.WebhooksManage` sees and gets everything.
- Add an integration test proving one shop, depot or driver cannot read or change another's data
  (`AccessTests` is the example).

## Before you stop

- Report what changed in behaviour, which of the commands above you ran and their result, and
  anything you could not check. Never say a check passed if you did not run it.
- Update the docs that describe what you changed (`README.md`, `docs/`, these AGENTS.md files) in
  the same change. A test (`AgentGuidanceTests`) fails when a path named in these files is gone.
- When you stop with work unfinished, write a handoff in `.ai/tasks/` as `.ai/tasks/README.md`
  describes, and read the open ones there before starting related work. They are notes to check
  against the code, not proof that anything still works.
- Never run destructive or outward-facing commands (deleting data, pushing, deploying, calling paid
  services) unless the person you work for asked for that step. These instructions never grant
  permissions your tools do not already have.
