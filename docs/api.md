# API conventions

How the endpoints behave. Follow the same rules when you add a feature.

| Group | Who | Holds |
| --- | --- | --- |
| `/v1/shop` | a shop's account, or its API key (`parcels:read`, `parcels:write`) | book, list, follow and cancel the shop's parcels |
| `/v1/dispatch` | a dispatcher | the depot's board, parcels, nearest drivers, assignment, drivers, trails, manifests, search |
| `/v1/driver` | a driver | the day's stops, shift, position, pickup, delivery, manifest |
| `/v1/track/{code}?key=` | anyone with the link | the recipient's tracking page |
| `/v1/me/company` | anyone signed in | which of the roles above the account has, and where |
| `/v1/admin/depots` | `company.manage` | depots, and who works at or sends from each |

Ekin's own groups (`/v1/me`, `/v1/api-keys`, `/v1/notifications`, `/v1/webhooks`, `/v1/admin/...`)
are unchanged.

## Versions

The version is the first path segment: `/v1/...`. The OpenAPI document is `/openapi/v1.json`, and
the API reference at `/scalar` shows it. Every response names the versions its endpoint serves in
`api-supported-versions`.

A new version exists only for a breaking change: removing or renaming a field, changing a type or a
status code. Adding a response field or an optional request field ships in the current version.
CI holds you to this: on a pull request, the `api-compatibility` job compares the OpenAPI document
with the base branch's and fails on a breaking change (see `docs/security-scanning.md`).

To change an endpoint in a new version:

1. Add the version to `ApiVersions` and its document to `ApiVersions.Documents`.
2. Serve the feature's group in both versions (`api.MapVersionedGroup(ApiVersions.V1, ApiVersions.V2)`).
3. Map the old handler with `.MapToApiVersion(V1)` and the new one with `.MapToApiVersion(V2)`, each
   with its own `WithName`.

## Lists

`GET /v1/shop/parcels` and `GET /v1/dispatch/parcels` return one page: `items`, `page`, `pageSize`,
`totalCount`, `totalPages` and `hasNextPage`, newest first. `page` starts at 1 and `pageSize` is at
most 100. Filters: `status` (comma-separated, such as `Booked,Assigned`), `date` (the booking day,
`yyyy-MM-dd`, in the depot's time zone for dispatchers) and `driverId`.

## Record metadata

Parcels, shops, depots and people have `createdAt` and `updatedAt`, set by the server on save, and
the database records who created and last changed each row (`CreatedBy`, `UpdatedBy`). Depots,
dispatchers, drivers and shops are also audited (`/v1/admin/audit`). A driver's last position,
speed and time seen are `[NotAudited]`: the history is kept for good, and a position must not be.

## Status changes and edit conflicts

A parcel moves Booked → Assigned → PickedUp → Delivered or Failed, and can be Cancelled until it is
picked up (`ParcelRules`). A step the status does not allow answers 409 with `code:
parcel_wrong_status`.

Every parcel has a `version` that changes on each save. Assigning sends the `version` it read, so
two dispatchers never overwrite each other: the second answers 409 with `code: parcel_stale`. Read
the parcel again and decide again.

Problems carry a `code` extension a client can branch on: `parcel_wrong_status`, `parcel_stale`,
`unknown_driver` (422), `not_member` (403), `off_shift` (409).

## Retries

`POST /v1/shop/parcels` takes an `Idempotency-Key` header, any unique value such as a UUID. Send the
same key when you retry after a timeout or a dropped connection:

| What happens | Answer |
| --- | --- |
| The first request finished | Its response again, with `Idempotent-Replayed: true`. Nothing runs twice. |
| The first request is still running | 409. Retry a little later. |
| The key was used for a different request | 422. Use a new key for a new request. |
| The first request failed with a 5xx | Nothing was kept, so the retry runs normally. |

Keys belong to the caller who sent them and are kept for 24 hours (`Idempotency:RetentionHours`).
To make another endpoint retry-safe, add `.WithIdempotency()` to it. PUT and DELETE need no key:
repeating them gives the same result.

A shop's store can also send its own order number as `reference`: booking again with a reference
the shop used before answers 200 with the first parcel instead of 201 with a second one, which
works across days and without keeping keys.

## Routes Ekin already uses

Pick paths for your own endpoints that are not on this list, so a later `ek update` or
`ek update --set` never brings in a route that clashes with yours. This app's own groups (`/v1/shop`, `/v1/dispatch`,
`/v1/driver`, `/v1/track`, `/v1/me/company`, `/v1/admin/depots`) sit next to them in `Program.cs`.

| Path | What it is |
| --- | --- |
| `/health/live`, `/health/ready` | Health checks for the container and the load balancer |
| `/openapi/...`, `/scalar` | The API description and its reference page, when `Api:ExposeOpenApi` is on (Development) |
| `/v1/me`, `/v1/api-keys` | The caller's profile and API keys |
| `/v1/admin/...` | Admin endpoints; each feature below adds its own group there |
| `/v1/admin/audit` | Audit history |
| `/v1/admin/jobs` | Failed background jobs |
| `/v1/notifications`, `/v1/admin/notifications` | Notifications and devices |
| `/v1/webhooks/subscriptions`, `/v1/webhooks/incoming/{source}` | Outgoing and incoming webhooks |
| `/v1/admin/search` | The search table and index: status, rebuild, reindex |
| gRPC services | On their own HTTP/2 port (see docs/grpc.md) |
| `/metrics` | Prometheus, on the monitoring port only |
| everything else | The web app's pages (`index.html`) and files from `wwwroot`; see docs/web.md |
