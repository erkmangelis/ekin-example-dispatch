# gRPC

Drivers' phones send their position over gRPC, next to the REST API: one long client stream per
shift costs far less than a request every few seconds. The service checks who the caller is once,
when the stream opens, and then each message is one `UPDATE` through the same `Positions.Check`
and `FleetStore.ReportPositionAsync` that `POST /v1/driver/position` uses, so both follow the same rules.

The contract is `src/Dispatch.Api/Features/Grpc/fleet.proto` (package `fleet.v1`):

| Method | What it does | Fails with |
| --- | --- | --- |
| `Positions/Stream` | Client stream of positions; answers how many were stored and ignored when the phone closes it | `PERMISSION_DENIED` (not a driver here), `FAILED_PRECONDITION` (off shift) |
| `Positions/Report` | One position, for phones that cannot hold a stream open | the same |

A position that is not plausible (out of range, from the future, older than ten minutes) or comes
sooner than `FleetLimits.MinReportInterval` after the last one is ignored, not fatal: a stream
goes on. Calls carry the driver's bearer token in the `authorization` metadata; a stream outlives
a short-lived token, so the app opens a new stream after refreshing it.

## The port

gRPC needs HTTP/2. Without TLS, HTTP/2 has to be spoken from the first byte ("h2c", prior
knowledge), and a port can't offer both that and HTTP/1.1. So gRPC has a port of its own, `8081`
(`Grpc:Port`), with HTTP/2 only, while 8080 stays HTTP/1.1 and HTTP/2 for REST and health checks.
In production TLS ends at the proxy or ingress, which forwards gRPC to 8081.

`docker compose up` publishes it on the host as `localhost:8082` (`GRPC_PORT`), because the dev
Keycloak already uses 8081. `dotnet run` listens on `localhost:5081`.

Browsers cannot call it: they speak neither h2c nor gRPC's trailers. The web app's driver view
uses `POST /v1/driver/position`; the demo's simulated drivers use the real gRPC stream.

## Try it

In Development the server answers gRPC reflection, so [grpcurl](https://github.com/fullstorydev/grpcurl)
needs no `.proto` file:

```bash
grpcurl -plaintext localhost:5081 list
grpcurl -plaintext -H "authorization: Bearer $TOKEN" -d '{"latitude":52.37,"longitude":4.89}' localhost:5081 fleet.v1.Positions/Report
grpcurl -plaintext localhost:5081 grpc.health.v1.Health/Check
```

Reflection is off outside Development: clients use the `.proto` file, not discovery.

## Health

`grpc.health.v1.Health/Check` with an empty service name answers `SERVING` when the readiness checks
pass, the same checks as `/health/ready`, so a load balancer or an orchestrator's `grpc` health probe can use it.

## Changing the contract

The `.proto` file is a public contract: field numbers are what goes over the wire.

- Add fields with new numbers; never reuse or renumber one. Mark a removed field `reserved`.
- A field that can be absent is `optional` (or a wrapper), so "not sent" differs from "empty".
- A change a client can't handle gets a new package (`fleet.v2`) next to the old one.
- Add a method to `PositionsGrpcService` and let it call the same store and checks as REST.

## Limits

Messages are limited to 1 MB (`MaxReceiveMessageSize`). Rate limits apply to the gRPC port too,
except the health service. Detailed error messages are only sent in Development.
