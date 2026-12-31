# The web app

`web/` holds the app's web app (React, Vite, TypeScript, Leaflet): the dispatch board, the driver's
phone, the shop and the public tracking page. The API serves it from its own origin.

## Working on it

```bash
dotnet run --project src/Dispatch.Api   # the API on http://localhost:5080
cd web && npm install && npm run dev     # the app on http://localhost:5173, with hot reload
```

The dev server passes `/v1` and `/demo` to the API, so the app calls the API
with plain relative paths (`fetch("/v1/...")`) both in development and once deployed.

`npm run build` type-checks and writes the app into `src/Dispatch.Api/wwwroot`, which git ignores.
The Dockerfile does the same in a Node stage, so the image holds the built app and no Node at run
time. CI builds it and runs `npm audit` on what ships.

## How the API serves it

- Files in `wwwroot` are served as they are. Vite names what it builds under `/assets/` after a hash
  of the contents, so those are cached for a year; everything else (`index.html`, `favicon.svg`) is
  checked again on every load, so a new release shows up at once.
- Every other `GET` that is not the API's gets `index.html`, so the app's own router can open
  `/track/{code}` from a link (`MapWebAppFallback` in `Infrastructure/WebApp.cs`).
- The API's own paths never get the page: anything under `/v1`, `/v2` and so on, `/health` and
  `/openapi` answer 404 from the API when nothing matches, not HTML with a 200. A client that calls a
  wrong API path sees the mistake. Add a prefix to `SecurityHeaders.IsApi` when you map routes of
  your own outside `/v{n}`.
- A file that is not there answers 404, not the page: anything under `/assets/`, or a path whose
  last segment has an extension (`/logo.png`). A tab left open during a deploy asks for the old
  build's hashed files; a 404 lets it fail plainly instead of running HTML as a script. Keep dots out
  of the app's own routes (`/track/DSP-7K2Q`, never a dotted name), or they answer 404 too.
- Without a built app (`wwwroot` empty), other paths answer 404.

## Content-Security-Policy

Pages get a policy that allows the app's own origin for scripts, styles and fonts, map tiles from
`tile.openstreetmap.org` (`img-src`), and calls to its own origin and the sign-in provider's
(`connect-src`, for the token exchange). Inline scripts and styles are refused, which Vite's build never needs.
Loosen one directive at a time in `Infrastructure/SecurityHeaders.cs` when the app needs it, for
example `img-src 'self' https://images.example.com` for pictures from another host. The API's own
responses keep the strict policy they had without a web app.

## Signing in

The app and the API share one origin, so there is no CORS to set up. Sign in at the provider with
an OpenID Connect library for the browser (authorization code with PKCE) and send its access token
in an `Authorization: Bearer` header on each call.

## Growing it

Use any framework Vite supports (React, Vue, Svelte, Solid): add its plugin to `web/vite.config.ts`
and keep `build.outDir` pointing at the API's `wwwroot`. Dependabot keeps the npm packages up to
date along with the .NET ones.

To host the app elsewhere (a CDN, its own domain), build it there instead, add its origin to
`Cors:AllowedOrigins`, and remove the `web` stage from the Dockerfile.
