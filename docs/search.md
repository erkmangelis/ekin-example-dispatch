# Search

Dispatchers find a parcel the way people describe it on the phone: part of the tracking code, the
recipient's name with a typo, the street, the shop or the shop's order number. Full-text search
with Meilisearch (Community Edition, MIT): typo tolerance, prefix search and fast ranking, in a
service of its own that the app feeds.

```http
GET /v1/dispatch/search?q=mila overtom&page=1&pageSize=20
```

The answer is a page of hits, best first, each with the parcel's id, a title (code and recipient),
a score and a snippet with the matched words in `<mark>` tags. The snippet is safe to put in a page
as HTML: everything else in it is escaped. A dispatcher finds only their depot's parcels.

## How it fits together

Search reads a table of its own, `SearchDocuments` (`Features/Search`), never the parcels table.
One row per parcel: its title, body (drop-off address, shop, reference, status), the depot as
`organizationId`, the shop as `ownerId`, and when it changed.

1. `ParcelService` saves a change and its integration event in one transaction (`docs/messaging.md`).
2. The event comes back from RabbitMQ to `ParcelEventsHandler`, which publishes an `AppEvents`
   event carrying the parcel as it is now.
3. `SearchIndexer`, one of the event sinks, writes the parcel's row. Going through the broker makes
   it durable: an app that stops right after the save still indexes the parcel when it is back.
4. The row is marked pending. `MeilisearchSyncLoop` sends pending rows to Meilisearch a moment
   later, in batches, and marks them done only if nothing changed them meanwhile.
5. Search asks Meilisearch, filtered by depot (and by shop, for a shop's own search).

Why a separate table rather than searching the parcels table:

- **Other features join without touching search.** Index something new by adding a `SearchKinds`
  value and a sink case; the search endpoint and the rebuild stay as they are.
- **The engine can change.** Every engine reads the same table.
- **It can be rebuilt.** The table holds nothing that is not in the parcels, so it is always safe
  to throw away and fill again.

## What users can type

Meilisearch forgives typos (`Bakkr` finds `Bakker`), matches the last word as a prefix
(`DSP-4K` finds `DSP-4KX7QM`) and ranks by how many words match, how close they are and where (code and recipient before the address). Phrases in quotes match exactly; `-word` excludes a word.

## Keeping it right

Rows can fall behind the parcels: parcels written by a script around `ParcelService`, or a lost
volume. Platform admins (permission `search.manage`) fix it:

| Endpoint | Does |
| --- | --- |
| `GET /v1/admin/search` | How many rows the table has, how many wait to be sent or failed, and what Meilisearch holds |
| `POST /v1/admin/search/rebuild` | Copies every parcel into the table again and removes rows for parcels that are gone |
| `POST /v1/admin/search/reindex` | Builds a fresh Meilisearch index from the table and swaps it in, so search keeps working meanwhile |

When the app starts and the table is empty (a new database, or after a restore without it), it
rebuilds by itself (`Search:RebuildWhenEmpty`).

Known limits, on purpose:

- Indexing runs after the parcel is saved, from its event. If it fails, the parcel is saved and its
  row is stale until the next change or a rebuild.

## Running Meilisearch

Compose runs `getmeili/meilisearch` with its data on the `search-data` volume, reachable only on this
machine. Set `MEILI_MASTER_KEY` in `.env` (at least 16 bytes); the API uses the same key. In
development, run it with `docker compose up -d search` and put the key in user secrets:

```bash
dotnet user-secrets --project src/Dispatch.Api set Search:Meilisearch:Key "<the key>"
```

The API calls it through an outbound client (`OutboundHttp:Meilisearch`), with timeouts, retries and
a host allowlist like every other outbound call. Losing the volume loses nothing: run a reindex.
Only Community Edition features are used; Meilisearch's Enterprise features are under the BUSL and
need a licence.
