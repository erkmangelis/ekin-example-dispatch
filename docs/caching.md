# Caching

Two kinds of cache, both set up in `src/Dispatch.Api/Infrastructure/Caching`:

- **HybridCache** keeps values your code asks for: each instance's memory first, then Redis, shared
  by every instance (Valkey in compose and the tests). Redis down means slower reads, never
  failed requests: the cache falls back to the source.
- **Output caching** keeps whole responses that are the same for everyone, in each instance's memory.

## HybridCache: values

The public tracking page is the example: recipients refresh it, so `GET /v1/track/{code}` reads
through HybridCache for five seconds (`TrackingEndpoints.CacheFor`), and `ParcelService` removes
the entry after every change, so a new status shows at once while a driver's moving position may
be a few seconds old.

```csharp
var tracked = await cache.GetOrCreateAsync(
    TrackingEndpoints.CacheKey(code),
    async token => await LoadAsync(code, parcels, fleet, token),
    new HybridCacheEntryOptions { Expiration = CacheFor, LocalCacheExpiration = CacheFor },
    cancellationToken: cancellationToken);
```

What HybridCache does for you:

- **One read per miss.** Callers that ask for the same key at once wait for one call to the source
  (no stampede when a popular entry expires).
- **Copies.** Values are stored serialized, so each caller gets its own copy and cannot change the
  cached one by accident. Mark a type `[ImmutableObject(true)]` (and make it truly immutable) to skip
  the copy.
- **Tags.** `RemoveByTagAsync("tracking")` would drop every entry with that tag.

Rules that keep cached data correct:

1. **Read through the cache only where a slightly old value is fine** (the tracking page), never
   where a decision depends on it. `ParcelService` reads the parcel from the database, so a status
   check never runs against a cached copy.
2. **Remove the entry after every save** that changes the data, as `ParcelService` does. Keys must
   be built from ids, never from user text: the tracking code is checked against its alphabet
   (`TrackingCodes.IsWellFormed`) before it becomes part of a key.
3. **Check access after the cache, not before.** The cache key has no secret in it, so the
   endpoint checks the link's key on the cached value; a wrong key never gets a right key's answer.
4. **"Not found" is cached too**, for five seconds: an unknown code cannot hammer the database.

### How fresh is it?

| Where | Lives for | Removed at once by a change on |
| --- | --- | --- |
| Redis | `Caching:ExpirationSeconds` (300) | any instance |
| An instance's memory | `Caching:LocalExpirationSeconds` (30) | that instance only |

So after a change, another instance can serve its in-memory copy for up to 30 seconds. Lower
`LocalExpirationSeconds` if that matters for your data; set it equal to `ExpirationSeconds` only for
data that never changes.
Values larger than `Caching:MaximumPayloadBytes` (1 MB) are never cached.

## Output caching: whole responses

An endpoint opts in with `.CacheOutput(CachePolicies.Shared)`; the response is kept for
`Caching:OutputExpirationSeconds` (60). The OpenAPI document is the example: building it reflects
over every endpoint, and it changes only on deploy.

The default rules never cache a response to a request that carries credentials (an `Authorization`
header or a cookie), or one that sets a cookie, and cache only `GET` and `HEAD` with status 200.
So output caching suits public, same-for-everyone responses; per-user data belongs in HybridCache
behind an access check. A response served from the cache carries an `Age` header.

To drop cached responses when data changes, tag the policy and evict the tag:

```csharp
options.AddPolicy("catalog", policy => policy.Tag("catalog").Expire(TimeSpan.FromMinutes(5)));
// After saving a change:
await outputCacheStore.EvictByTagAsync("catalog", cancellationToken);
```

## Running Redis

Compose runs Valkey 9 (`cache`), the BSD-licensed continuation of Redis that the same client talks
to. It keeps nothing on disk and drops the least recently used keys at `CACHE_MAX_MEMORY` (128 MB),
because it is a cache: losing it only costs slower reads until it fills again. Set `CACHE_PASSWORD`
in `.env`. Several apps can share one Redis: each one prefixes its keys with its name.

To use a managed Redis (Azure Cache for Redis, Upstash, ElastiCache), remove the `cache` service and
set `ConnectionStrings__Cache`, for example `my-cache.example.com:6380,password=...,ssl=true`.

`/health/ready` fails while Redis does not answer. The API keeps serving without Redis (reads go to
the database), so remove the check's ready tag in `CachingSetup` if you would rather stay in the
load balancer.
