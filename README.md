# Courier dispatch: an Ekin example

Same-day courier dispatch for a small delivery company, built with [Ekin](https://getekin.dev) 1.5.0
(updated to 1.9.0) as an example and a lab test of the template. Shops book parcels (by hand or from their web store with
an API key), a dispatcher gives them to drivers with the nearest ones suggested, drivers report where
they are and pick up and deliver from their phone, and recipients follow their parcel on a map through
a link with a key in it. The company, its people and its parcels are made up; the streets are real.

What it had to do: [docs/needs.md](docs/needs.md). What fit in Ekin and what did not:
[docs/findings.md](docs/findings.md).

![The dispatch board](docs/screenshots/board.png)

## Try it

With [Docker Desktop](https://www.docker.com/products/docker-desktop/) running, from this folder:

```bash
docker compose -f compose.demo.yaml up --build
```

Open <http://localhost:8080>. The first build takes a few minutes. Every browser tab gets a depot of
its own: the whole sample company with a dispatcher, six drivers, three shops and a morning's parcels.
The tabs on top switch between the dispatcher, the driver Sam Jansen and the shop Bloem & Zo; the page
plays the other five drivers, who drive to their stops, pick up and deliver. Give a waiting parcel to
the nearest driver, start Sam's shift and deliver one, book a parcel as the shop and open its tracking
page. Close the tab to start fresh; nobody sees what anyone else did. Instead of a hosted sign-in
provider, the demo signs its own tokens, which the API checks the way it checks any provider's. Stop
with `Ctrl+C`; nothing is kept. Port 8080 taken? `DEMO_PORT=8090 docker compose -f compose.demo.yaml up --build`.

| | |
| --- | --- |
| ![A parcel with the nearest drivers](docs/screenshots/assign.png) | ![The driver's phone](docs/screenshots/driver.png) |
| ![The shop's parcels](docs/screenshots/shop.png) | ![The recipient's tracking page](docs/screenshots/tracking.png) |

## How it was made

```bash
ek new Dispatch --auth oidc --db postgres --architecture modular --messaging rabbitmq --worker \
  --geo --fulltext meilisearch --webhooks --notifications --grpc --documents --cache redis \
  --monitoring --aspire --helm --agents claude
```

The first commit is that output, untouched, so `git diff` from it shows everything added for
dispatch. Why each option: [docs/findings.md](docs/findings.md#the-command-and-why). The business code
is two modules, `src/Modules/Fleet` (depots, dispatchers, drivers, positions) and `src/Modules/Parcels`
(shops, parcels, their timeline); their endpoints, the integration event handlers and the pickup saga
are in `src/Dispatch.Api/Features/`, the web app in `web/` and the demo-only parts in
`src/Dispatch.Api/Demo/` and `web/src/demo/`. The slim bar on top of the app is demo-only; it tells the
same story inside the app and can be hidden.

## Develop

The rest of this file is Ekin's own guide to the generated API, kept as it came, with dispatch in
place of Ekin's notes example. Build the web app once with `cd web && npm ci && npm run build`
(or run `npm run dev` beside the API for hot reload).

### Run it

```bash
cp .env.example .env                 # set the passwords and keys it asks for
docker compose up -d db search broker
docker compose --profile sso up -d keycloak   # the development sign-in, see "Sign in"
dotnet user-secrets set ConnectionStrings:Default "Host=localhost;Database=app;Username=app;Password=<the same password>" --project src/Dispatch.Api
docker compose up -d cache           # set CACHE_PASSWORD in .env first
dotnet user-secrets set ConnectionStrings:Cache "localhost:6379,password=<the same password>" --project src/Dispatch.Api
dotnet run --project src/Dispatch.Api
dotnet run --project src/Dispatch.Worker    # in a second terminal: runs the jobs the API queues
```

Or start everything at once with .NET Aspire (Docker must be running), which also opens a dashboard
with every app's logs, traces and metrics: `dotnet run --project src/Dispatch.AppHost`. See
[docs/aspire.md](docs/aspire.md).

Open <http://localhost:5080/scalar> for the API reference. Health: `/health/live` and `/health/ready`.
[docs/api.md](docs/api.md) covers paging, filtering, concurrent edits and safe retries, and
[docs/background-work.md](docs/background-work.md) covers work that runs outside requests.
[docs/search.md](docs/search.md) covers full-text search, what users can type and rebuilding the index.
[docs/geospatial.md](docs/geospatial.md) covers points, distances, the nearest drivers and trails.
[docs/documents.md](docs/documents.md) covers the drivers' manifests as PDF and CSV.
[docs/web.md](docs/web.md) covers the web app in `web/` that the API serves.
[docs/notifications.md](docs/notifications.md) covers the in-app inbox, preferences, push and SMS.
[docs/webhooks.md](docs/webhooks.md) covers signed incoming and outgoing webhooks.
[docs/outbound-http.md](docs/outbound-http.md) covers calling other services safely.
[docs/caching.md](docs/caching.md) covers HybridCache, output caching and how fresh cached data is.
[docs/messaging.md](docs/messaging.md) covers integration events over RabbitMQ, the outbox and inbox,
and the saga that watches every pickup.
[docs/grpc.md](docs/grpc.md) covers the drivers' position service, its port, health checks and changing
the `.proto` contract.
[docs/architecture.md](docs/architecture.md) covers the project layout and the tests that keep
dependencies pointing the right way.
[docs/analyzers.md](docs/analyzers.md) covers the project's own code rules (EK0001 and on).
[docs/localization.md](docs/localization.md) covers answering in English, Turkish or another language,
and [docs/feature-flags.md](docs/feature-flags.md) turning features on and off without a deploy.

### Sign in

Accounts live in your OpenID Connect provider (Keycloak, Entra ID, Auth0 and so on). Clients sign in
there and call the API with the provider's access token: `Authorization: Bearer <accessToken>`.
Set `Oidc:Authority` (the issuer) and `Oidc:Audience` (the `aud` the provider gives this API), and
`Oidc:RoleClaim` if roles are not in a `roles` claim. Development points at a Keycloak realm on
<http://localhost:8081>; start it with `docker compose --profile sso up -d keycloak` and get a token
for the seeded people. The web app signs in there with the authorization code flow (PKCE): open it,
press Sign in and use `dispatcher@example.com`, `driver@example.com` or `shop@example.com`, password
`dev-password`. Development seeds the sample company with those emails, so each account links itself
to its place on the first sign-in. Nobody else gets in: the provider owns the accounts, but the company
decides who works where (`POST /v1/admin/depots/{id}/members` and `/shops`, with `company.manage`).
Building the web app for another provider: set `VITE_OIDC_AUTHORITY` and `VITE_OIDC_CLIENT_ID`.

Customers who sign in with their company's SAML or OIDC identity provider go through the same
provider: see [docs/enterprise-sso.md](docs/enterprise-sso.md).

### Roles and permissions

Endpoints check permissions; roles grant them. `src/Dispatch.Api/Features/Auth/Permissions.cs`
lists both: `admin` can do everything, `auditor` can read everything. Admin endpoints live under
`/v1/admin`, for example `GET /v1/admin/depots`. Who is a dispatcher, driver or shop is not a role
but a place in the company (`GET /v1/me/company`).
Roles come from the provider's tokens (`Oidc:RoleClaim`). Create realm or app roles named `admin`
and `auditor` there and assign them to users.

### API keys

Scripts and other services call the API with a key instead of a user session. A signed-in user
creates one, and the response shows the key once:

```http
POST /v1/api-keys
{ "name": "Web store", "scopes": ["parcels:read", "parcels:write"], "expiresInDays": 90 }
```

Send it as the `X-Api-Key` header. A key acts as its owner but only within its scopes
(`parcels:read`, `parcels:write`), only on a shop's parcel endpoints, and it never reaches `/v1/api-keys` or `/v1/admin`. Only a SHA-256
hash is stored. `POST /v1/api-keys/{id}/rotate` issues a replacement and keeps the old key working
for `overlapHours` (default 0), and `DELETE /v1/api-keys/{id}` revokes it.
The provider owns the accounts, so the API cannot see that a person was removed or blocked there:
their keys keep working until they expire (365 days at most). Revoke a leaving person's keys
(`DELETE /v1/api-keys/{id}` as them, or delete their rows in `ApiKeys`) when you remove them at the
provider. Keys carry no roles here, so a policy that asks for a permission refuses every key.

### Profile and preferences

`GET /v1/me` returns the signed-in user's id, email, roles, permissions and profile, so a frontend
can shape its UI in one call. `PUT /v1/me/profile` replaces the profile: `displayName`, `timeZone`
(IANA, such as `Europe/Istanbul`), `locale` (such as `tr-TR`) and `theme` (`system`, `light` or
`dark`). Users without a saved profile get UTC, `en` and `system`.

## Test it

```bash
dotnet build
dotnet format --verify-no-changes
dotnet test
```

Integration tests start a throwaway PostgreSQL container with Testcontainers, so Docker must be running.
They also start a Valkey container for the cache.
Integration tests also start a throwaway RabbitMQ container for the messaging tests.
`tests/Dispatch.ArchitectureTests` fail when a project uses one it must not (see [docs/architecture.md](docs/architecture.md)).
CI (`.github/workflows/ci.yml`) runs the same commands with warnings as errors, then starts the
container and runs the k6 load test in `loadtest/` against it ([docs/load-testing.md](docs/load-testing.md)).
`.github/workflows/security.yml` and `codeql.yml` check for vulnerable packages, leaked secrets
and code flaws ([docs/security-scanning.md](docs/security-scanning.md)).

## Layout

To add your own feature, [docs/add-a-feature.md](docs/add-a-feature.md) builds one step by step,
with the code and why each part is written that way.

```text
src/Dispatch.Api/
  Program.cs              composition root
  Infrastructure/         options, ProblemDetails, OpenAPI, rate limits, CORS, security headers, telemetry,
                          health, languages, feature flags
  Infrastructure/Idempotency/  Idempotency-Key handling for retried writes
  Infrastructure/Http/    clients for other services: timeouts, retries, allowed hosts
  Infrastructure/Jobs/    background work: the scoped background loop and Hangfire jobs
  Infrastructure/Caching/ HybridCache and output caching setup
  Infrastructure/Messaging/  Wolverine: RabbitMQ, outbox and inbox, durable local queues
  Infrastructure/Documents/  CSV and Excel in and out, PDF reports and their fonts
  Resources/              messages in English (Messages.resx) and Turkish (Messages.tr.resx)
  Features/Parcels/       the shop's endpoints, ParcelService, tracking links, the pickup saga
  Features/Fleet/         the dispatch board, the driver's endpoints, manifests, fleet jobs
  Features/Tracking/      the recipient's tracking page (anonymous, cached)
  Features/Members/       who someone is in the company, linked by verified email
  Demo/                   demo only: a depot per visitor and the demo's token issuer
  Features/Notifications/ inbox, preferences, push (FCM, APNs) and SMS (Twilio) delivery
  Features/Webhooks/      signed incoming and outgoing webhooks with their logs
  Features/Grpc/          fleet.proto and the positions service, its own HTTP/2 port and health checks
  Features/Search/        the search table, its indexer and rebuild, and the search endpoint
  Features/Auth/          access-token validation for the OpenID Connect provider
  Data/                   AppDbContext, entity configuration, audit interceptor, migrations, development seed
  Features/Audit/         audit history endpoints
src/Dispatch.SharedKernel/    types every module may use: paging, sorting, record metadata
src/Modules/Fleet/        depots, dispatchers, drivers and positions, with its .Contracts (events)
src/Modules/Parcels/      shops, parcels and their timeline, with its .Contracts (events)
src/Dispatch.Analyzers/  the project's own code rules, with code fixes in Dispatch.Analyzers.CodeFixes
src/Dispatch.Worker/     runs the API's jobs in its own process and container
src/Dispatch.AppHost/    .NET Aspire: starts the apps and the database for local development
tests/Dispatch.Api.UnitTests/
tests/Dispatch.Api.IntegrationTests/
tests/Dispatch.Analyzers.Tests/
tests/Dispatch.ArchitectureTests/
loadtest/                 k6 load test
web/                      the web app (React, Vite, TypeScript, Leaflet), built into the API's wwwroot
keycloak/                 the development realm
monitoring/               collector, Prometheus, alert rules, Alertmanager, Tempo, Loki, Grafana dashboards
deploy/helm/              the Helm chart for Kubernetes
```

Add a module by copying `src/Modules/Parcels`: see [docs/architecture.md](docs/architecture.md).

## Ship it

`docker compose up -d --build` runs the production image locally. [docs/deployment.md](docs/deployment.md)
covers the Raspberry Pi or VPS setup with HTTPS through a Cloudflare Tunnel.
[docs/kubernetes.md](docs/kubernetes.md) covers installing the Helm chart on a cluster, and
`scripts/kind-deploy.sh` tries it on a throwaway local one.
`docker compose --profile monitoring up -d` adds Prometheus, Grafana, Tempo, Loki and alerts; see
[docs/monitoring.md](docs/monitoring.md).
[docs/database.md](docs/database.md) covers migrations, the migration bundle and backups, and
[docs/dapper.md](docs/dapper.md) hand-written SQL for a hot read path.

## Secrets

Nothing secret lives in the repository. Development uses user secrets; containers read environment
variables from `.env`, which git ignores. The app refuses to start when a required setting is
missing or invalid.

## Update from the template

`template-origin.json` records the template version and options this project was generated with.
With the [`ek` tool](https://github.com/erkmangelis/dotNET-Template/blob/main/docs/cli.md), run
`ek update` on a clean git working tree to take a newer template version's changes: it merges them
into your files, marks conflicts for review and never overwrites what you changed.
