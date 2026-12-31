# Messaging

The parcels and fleet modules publish **integration events** (facts other services may react to)
over **RabbitMQ**, with [Wolverine](https://wolverinefx.net) (MIT). Setup is in
`src/Dispatch.Api/Infrastructure/Messaging/MessagingSetup.cs`.

| Piece | Where | What it does |
| --- | --- | --- |
| Events | `src/Modules/*/*.Contracts` | `ParcelBooked`, `ParcelAssigned`, `ParcelUnassigned`, `ParcelPickedUp`, `ParcelDelivered`, `ParcelFailed`, `ParcelCancelled`, `DriverShiftStarted`, `DriverShiftEnded`: public records, a contract like the HTTP API |
| Outbox | app database, schema `wolverine` | events are saved with the change and sent after it commits |
| Inbox | app database | incoming messages are stored first, so a duplicate is handled once |
| Reactions | `ParcelEventsHandler`, `FleetEventsHandler` | the fleet's stop list, webhooks and search (through `AppEvents`), notifications |
| Workflow | `Features/Parcels/PickupWatch.cs` | a saga: a parcel assigned but not picked up in time alerts the depot's dispatchers |
| Broker | `broker` in `compose.yaml` | RabbitMQ 4.2 with the management UI on http://localhost:15672 |

## Why an outbox

Saving a parcel and sending `ParcelAssigned` are two systems. Without an outbox one can happen
without the other. `ParcelService` does both in one database transaction instead:

```csharp
await using var transaction = await outbox.DbContext.Database.BeginTransactionAsync(cancellationToken);
// ... the change, checked against ParcelRules and the version ...
await outbox.PublishAsync(new ParcelAssigned(...));                 // stored in the same transaction
await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);   // commit, then send
```

If RabbitMQ is down the event stays in the outbox table and goes out when the broker is back;
`MessagingTests` stops the broker, assigns a parcel, starts the broker and checks the saga still
runs. Delivery is **at least once**: handlers are idempotent (the stop list is set, not counted;
webhooks and notifications run once per message id through `JobIdempotency`).

This service also consumes its own events, through its queue bound to its own exchange like any
other subscriber. That is what makes webhooks and search durable: the handlers hand the parcel to
`AppEvents` inside the delivered message, so a crash before that only delays it.

## App events through the outbox

`AppEvents.PublishAsync(outbox, appEvent)` (Ekin 1.9) stores an app event in the outbox with the
change; after the commit it goes to a durable local queue in the API, where `AppEventMessageHandler`
hands it to the listeners (webhooks, search). The parcels do not need it: their app events already
come from integration events, which also carry them to other services. It is there for a change
that has no integration event of its own, and `MessagingTests` proves the path with this app's
`ParcelAppEvent`. Listeners can see an event twice, so they must be safe to run twice.

## The worker sends, the API handles

The worker registers a send-only bus (`builder.AddMessaging(listen: false)`): no handlers, no
listening. A job in the worker publishes through `IDbContextOutbox<AppDbContext>` exactly as an
endpoint does, and the message goes to the exchange (integration events) or the API's queue (app
events), so each message keeps one handler in one process. `EndSilentShiftsJob` does this: it ends
the shift of a driver whose phone went quiet and publishes `DriverShiftEnded`, which the API's
`FleetEventsHandler` turns into a notification for the dispatchers. `compose.yaml` and the AppHost
give the worker the broker's connection string.

## The pickup watch

`PickupWatch` is a saga, a small state machine kept in the database:

1. `ParcelAssigned` starts it and schedules `PickupDue` for `Messaging:PickupDueSeconds` later.
2. `ParcelPickedUp`, `ParcelUnassigned` or `ParcelCancelled` for the same parcel completes it.
3. If `PickupDue` arrives first, it publishes `PickupOverdue`, and every dispatcher of the depot
   gets a notification.

Wolverine gives the messages a saga handles **to the saga alone**: a second handler of
`ParcelAssigned` elsewhere is never called (neither in Wolverine 6's combined mode nor in the
separated mode). So the watch also does the rest of what those four events mean, by calling
`ParcelEventsHandler.OnAsync`, and `MessagingSetup` calls `AssertNoCombinedHandlers()` so a second
handler of any message fails at startup instead of being skipped.

## Order

The service's queue is handled one message at a time (`.Sequential()`), so a parcel's
`ParcelUnassigned` is never handled after the `ParcelAssigned` that followed it (a reassignment
publishes both in one transaction).

## Writing a handler

- A public class whose name ends in `Handler` or `Consumer` (Wolverine finds no other name; it
  only logs a warning), with a public `Handle(TEvent message, ...)` method.
- Wolverine generates code that calls it from an assembly of its own, which sees only public types,
  and it refuses `IServiceProvider` as a parameter. The app's services are internal, so a handler
  takes `IServiceScopeFactory` and resolves them in `MessageScope.RunAsync`.
- A saga takes the messages it handles alone (see the pickup watch above); `AssertNoCombinedHandlers()`
  fails startup when a message has two handlers.
- The code analyzers forbid a class name ending in `EventHandler` (CA1711), hence `ParcelEventsHandler`.

Change events like an HTTP API: add fields, never rename or remove one, and publish a new event type
for a breaking change, because other services deploy on their own schedule.

## Settings

| Setting | Default | Meaning |
| --- | --- | --- |
| `ConnectionStrings:Messaging` | none | `amqp://user:password@host:5672`; compose sets it from `RABBITMQ_PASSWORD` |
| `Messaging:AutoProvision` | `true` | create the exchange and queue at startup; turn off where operations owns the broker |
| `Messaging:PickupDueSeconds` | `2700` | how long an assigned parcel may wait at the shop before dispatchers hear about it |

## Generated code

Wolverine generates the glue code for each handler and compiles it at startup
(`WolverineFx.RuntimeCompilation`). That costs a second or two on a cold start. To skip it, generate the
code ahead of time: end `Program.cs` with `return await app.RunJasperFxCommands(args);`, run
`dotnet run --project src/Dispatch.Api -- codegen write`, commit the `Internal/Generated` folder and set
`options.CodeGeneration.TypeLoadMode = TypeLoadMode.Static`. Regenerate whenever a handler changes.

## Tests

`tests/Dispatch.Api.IntegrationTests/Messaging` starts a RabbitMQ container and runs real flows:
a parcel nobody picks up alerts the dispatcher, a picked-up one does not, the stop list follows the
events, an event waits out a broker stop in the outbox, an app event goes through the outbox with
its data, and the worker's silent-shift job reaches the API's handler. The tests shorten the wait to seconds.
