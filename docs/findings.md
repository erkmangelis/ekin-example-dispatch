# Findings: building courier dispatch with Ekin 1.5.0

This app is the fourth lab test of [Ekin](https://getekin.dev). It was picked to use the options the
first three never touched: OpenID Connect sign-in, the modular architecture, RabbitMQ messaging with
a saga, a separate worker, PostGIS, Meilisearch, webhooks, notifications, gRPC, documents, a shared
Redis cache, monitoring, Aspire and Helm, fourteen options in one project. The needs were written
first ([needs.md](needs.md)), before looking at Ekin's options, so the project decided and the
template had to fit. Below is what fit, what was missing, what was in excess and what was confusing.

Findings marked **(repeat)** also came up in
[booking](https://github.com/erkmangelis/ekin-example-booking/blob/main/docs/findings.md), the
[support desk](https://github.com/erkmangelis/ekin-example-support-desk/blob/main/docs/findings.md)
or [sensors](https://github.com/erkmangelis/ekin-example-sensors/blob/main/docs/findings.md), with
which ones in brackets. Demo-only machinery is kept apart at the end, so it counts neither for Ekin
nor against it.

**The short answer: the fourteen options work together, and the platform held.** The untouched
output built and passed its 335 tests, and none of the options fought another. What cost the most
time was not missing features but **Wolverine's rules, which Ekin's generated code never meets**:
handlers that are silently not found, handlers that cannot see the app's internal services, and a
saga that silently takes a message away from a plain handler. All three are easy to hit the moment
an app writes its first real handler, and none is mentioned in the generated guidance.

## The command and why

```bash
ek new Dispatch --auth oidc --db postgres --architecture modular --messaging rabbitmq --worker \
  --geo --fulltext meilisearch --webhooks --notifications --grpc --documents --cache redis \
  --monitoring --aspire --helm --agents claude
```

| Option | Why |
| --- | --- |
| `--auth oidc` | The company already has single sign-on; the app must keep no passwords. |
| `--architecture modular` | Fleet and parcels as separate parts that could become services later. |
| `--messaging rabbitmq` | Changes must reach search, webhooks and other services without being lost; a pickup that does not happen must be noticed. |
| `--worker` | Scheduled and slow work off the API's machines. |
| `--geo` | Nearest drivers, positions and trails. |
| `--fulltext meilisearch` | Find a parcel by a half-remembered name or street, with typos. |
| `--webhooks` | Shops' stores hear about their parcels without polling. |
| `--notifications` | A driver hears about each new stop; dispatchers about trouble. |
| `--grpc` | A long-lived position stream from drivers' phones. |
| `--documents` | Drivers' manifests as PDF and CSV. |
| `--cache redis` | The public tracking page is read far more than parcels change, across instances. |
| `--monitoring`, `--aspire`, `--helm` | Metrics and traces from day one; local orchestration; Kubernetes. |
| `--agents claude` | The build was done by an AI agent, and the AGENTS.md rules are part of what was tested. |
| Left at none | Tenancy (one company), billing, storage, AI, real-time push to browsers. |

## Fine: what fit without a fight

- **The combination itself.** Fourteen options generated a project that built with warnings as
  errors and passed all 335 tests before a line was changed. Compose, the Helm chart and the
  AppHost all listed every service.
- **OpenID Connect.** Validating a provider's tokens is a few lines, and `Oidc:RoleClaim` with a
  dotted path read Keycloak's realm roles. Because the demo had to stand in for the provider, it
  was tested from the other side too: a tiny issuer with a discovery document and a key set, and
  the API's validation accepted its tokens unchanged.
- **The outbox and inbox.** `IDbContextOutbox` saved the parcel and its event in one transaction,
  and the durable inbox made handlers run once per message. Scheduled messages (`PickupDue`) were
  stored and delivered after a restart.
- **PostGIS through NetTopologySuite.** `geography` points, `IsWithinDistance` and ordering by
  `Distance` translated to the right SQL with a GiST index; "nearest drivers" is one query.
- **Meilisearch.** The search table plus outbox loop kept Meilisearch in step and survived it being
  down. Typo tolerance found "prinsengrcht". Filtering by depot was a field on the search row.
- **gRPC.** A client-streaming `Report` call with its own port, health checks and reflection, next
  to REST, with the same rules underneath. The proto-as-contract guidance was right.
- **Webhooks, notifications, documents, caching.** Standard Webhooks signing and retries, the
  notification inbox and preferences, the PDF and CSV builders (formula cells defused) and
  HybridCache over Valkey were used as they came, with small additions noted below.
- **AGENTS.md as guard rails.** **(repeat of a fine, all three)** `TimeProvider`, ProblemDetails,
  `[LoggerMessage]`, the analyzers and the architecture tests kept a large change consistent.

## Missing: what had to be built by hand

1. **No way to add people under OIDC.** **(repeat, booking, support desk and sensors, in a new
   form)** The provider owns the accounts, but nothing in the app says who is a dispatcher, a driver
   or a shop. The company adds people by email (`POST /v1/admin/depots/{id}/members`) and an account
   links itself to its place on its first sign-in with that email verified. Suggest an
   "invite by email, link on first sign-in" piece for `--auth oidc`, since every OIDC app with its
   own data needs it.
2. **AppEvents do not ride the message bus.** `AppEvents.PublishAsync` (webhooks, search) runs in
   process after the save, so an event is lost if the app stops in between, even in a project that
   has a durable outbox. Here the integration event handlers call it, so it inherits the outbox.
   Suggest: with `--messaging`, route `AppEvents` through it by default.
3. **Webhook subscriptions are for the operator only.** **(new)** Ekin's webhooks are one list for
   the whole system. A shop must manage its own subscriptions and get only its own parcels' events,
   so subscriptions got an owner and the dispatcher filters by it. Suggest an owner on subscriptions.
4. **The worker has no message bus.** `--worker` runs Hangfire jobs but does not register Wolverine,
   and the API does not run Hangfire's server. So a job that must publish an integration event has
   nowhere to run: "a shift that goes silent" became a `ScopedBackgroundLoop` in the API instead.
   Suggest registering the bus (send-only) in the worker.
5. **Geo lives in its own context, without the outbox.** The generated places example has its own
   `PlacesDbContext`, so a parcel (with a point) and its event could not be saved in one transaction
   there. Geo moved into the main context; the NTS plugin then adds `postgis` to every model, which
   is fine but undocumented.
6. **Audit cannot store a geometry, nor leave a property out.** The audit interceptor serialises
   changed values as JSON; a `Point` came out as its whole object graph. It now writes WKT. A
   driver's position must not be kept forever in the audit log, and there is no per-property
   opt-out, so drivers are not audited at all. Suggest `[NotAudited]` (the support desk had one of
   its own) and a geometry converter when `--geo` is on.
7. **Front-end hosting.** **(repeat, all three)** Static files, the SPA fallback, a CSP for app pages
   (now with map tiles and the provider's token endpoint) and the Node stage in the Dockerfile were
   copied a fourth time.
8. **CI's container job fails on a fresh project.** **(repeat, all three)** `ci.yml` writes no
   `MEILI_MASTER_KEY`, `RABBITMQ_PASSWORD` or `OIDC_*` to `.env`. Fixed before the first push.

## Excess: what came along and was not needed

1. **The notes example is woven through everything.** **(repeat, all three; the biggest cost every
   time)** Here it spans a module, a gRPC service, a search source, a geo example, a saga and a
   second API version. Removing it touched 33 test files and 17 docs. Suggest `--example none`.
2. **A second API version only for notes.** **(repeat, all three)**
3. **The places example** (GeoJSON areas, its own context) did not match what a fleet needs and was
   removed.

## Confusing: what cost time

1. **Wolverine finds handlers by name, and silently.** A class named `ParcelEventHandlers` was never
   discovered: the name must end in exactly `Handler` or `Consumer`, and Wolverine only logs a
   warning. Renamed, then CA1711 (in Ekin's analyzer set) refused names ending in `EventHandler`, so
   the classes are `ParcelEventsHandler` and `FleetEventsHandler`. Suggest a line in
   `docs/messaging.md` and an architecture test that every `Handle` method is discovered.
2. **Handlers cannot see the app's services.** Wolverine's generated code sees only public types,
   while Ekin's rule is `internal` everywhere, and Ekin's setup forbids `IServiceProvider` in
   handlers (`ServiceLocationPolicy.NotAllowed`). Ekin's only example handler just logs, so it never
   meets this. Handlers now take `IServiceScopeFactory` and resolve their services in
   `MessageScope.RunAsync`. Suggest shipping that helper and saying so in the guidance.
3. **A saga swallows its messages.** The pickup saga (`PickupWatch`) starts on `ParcelAssigned` and
   ends on `ParcelPickedUp`. A plain handler for the same messages (notify the driver, update the
   fleet's stop list) never ran, in either of Wolverine's multiple-handler modes, and nothing said
   so. The work moved into the saga's `Start`, `Handle` and `NotFound` methods, and
   `AssertNoCombinedHandlers()` now fails startup if it happens again. **This cost the most time of
   the whole build** and is the strongest candidate for Ekin's messaging docs.
4. **`GET /v1/me` is taken.** Ekin's profile endpoint owns it, so the company's own "who am I here"
   went to `/v1/me/company`. Ekin's route table is not listed anywhere, so the clash showed up as an
   ambiguous-route failure in tests.
5. **Settings in minutes are slow to test.** The pickup deadline was `PickupDueMinutes`, minimum 1;
   it became `PickupDueSeconds` so the saga's test waits three seconds instead of a minute.
6. **"Never set `CreatedAt` by hand" vs sample data.** **(repeat, all three)** The morning's sample
   parcels need past times.
7. **Manifests "in the background".** The needs said manifests are made in the background; with a
   few dozen stops a PDF takes milliseconds, so they are made in the request. A job would have been
   ceremony, so this is the needs being wrong rather than Ekin.
8. **Dependabot opens failing PRs on day one.** **(repeat, all three)** Turned off before the first
   push again.

## Update to Ekin 1.9.0 (2026-12-31)

The app was moved from 1.5.0 to 1.9.0 with `ek update`, then `ek update --set web=true`.

What 1.9.0 settled from the list above:

- **The worker has a bus** (finding 4). The worker sends through the same outbox, listening to
  nothing. The silent-shift loop in the API became `EndSilentShiftsJob`, a recurring job the worker
  runs; its `DriverShiftEnded` reaches the API's handler (`MessagingTests` proves it).
- **AppEvents can ride the outbox** (finding 2). `AppEvents.PublishAsync(outbox, event)` works here
  with the app's own event data (tested). The parcels keep handing their app events out from the
  integration event handlers: that path was already durable and also feeds other services.
- **`[NotAudited]` and geometry as text** (finding 6). Drivers are audited now, without their
  position, speed and time seen. The app's own WKT code is the template's now.

How the update went:

- `ek update` 1.5.0 to 1.9.0: 22 files with conflicts (12 of them docs or tests), 6 merged cleanly
  with the app's changes, one duplicate warned about (`dotnet-ef` in `dependabot.yml`). The build
  and all 377 tests passed once the markers were resolved.
- Not caught: `AssertNoCombinedHandlers()` twice in `MessagingSetup.cs` (both sides added it; the
  duplicate check skips files that also have conflicts), and the "your project" side of that file's
  conflict showed `.Sequential();` twice where the app has it once (`git merge-file` on the same
  three files gives it once).
- The app took out Ekin's notes sample by hand at 1.5.0, so its spec now says `example: notes`, and
  every update brings notes tests, docs (`docs/add-a-feature.md`) and doc comments back.
  `ek remove-example` refuses: modular, messaging, Meilisearch, gRPC and documents need the notes.
- `ek update --set web=true` on an app that already served its own React app: 12 conflicts (8 in
  `web/`), the duplicates warned about (fallback mapped twice, two `.gitignore` lines), plus two it
  did not see: `UseWebApp()` both in `Program.cs` and in the template's `ApiDefaults.cs`, and a
  clean-merged line in `SecurityHeaders.cs` that did not compile. It added a starter `main.ts`
  next to the app's `main.tsx`. Kept from Ekin: 404 for missing files, HEAD, `no-cache` pages, the
  CI web job, `docs/web.md`, 13 tests. 390 tests passed afterwards.

## What a real dispatch product still needs that this app does not do

Route optimisation, pricing and invoices, proof-of-delivery photos and signatures, more than one
city, a native driver app and SMS to recipients. They were left out on purpose ([needs.md](needs.md)).
Addresses are picked from a list or a map click; a real product needs a geocoder.

## Demo-only (not counted for or against Ekin)

So that every visitor can change anything without others seeing it:

- `Demo:Enabled` turns it on. Each browser tab gets a depot of its own: the whole sample company,
  with accounts whose emails exist only in that visit. The app's own access rules keep visitors
  apart (another depot's parcel answers 404), so all visitors share one database. A database per
  visitor, as the other examples do, would have fought Wolverine, which keeps its inbox, outbox and
  saga state in one database.
- Instead of a hosted provider, `DemoIssuer` signs tokens with a key made at startup and publishes a
  discovery document and key set under `/demo/oidc`. `Oidc:Authority` points at it, so the API's
  token validation runs unchanged.
- Visits end after two hours; the sweep deletes their depot and everything in it.
- The page plays five of the six drivers through the real driver endpoints with their own tokens.
- The Ekin bar on top and its "How it's built" panel.

All of it lives in `src/Dispatch.Api/Demo/` and `web/src/demo/`, and a real deployment leaves it off.
