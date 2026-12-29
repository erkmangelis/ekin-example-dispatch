# Architecture

This project is a **modular monolith**: one deployable app, with the business code split into modules
under `src/Modules/`. Each module owns its data and rules, and the others may use only what it makes public.

```text
                    Dispatch.Api (host: HTTP, auth, files, jobs, AppDbContext)
                      │                │
          Dispatch.Modules.Fleet   Dispatch.Modules.Parcels
                      │                │
                    Dispatch.SharedKernel (paging, sorting, record metadata)
```

| Project | Holds | May use |
| --- | --- | --- |
| `Dispatch.SharedKernel` | types every module needs: paging, sorting, record metadata, soft delete | nothing but .NET |
| `src/Modules/<Module>/Dispatch.Modules.<Module>` | the module's entity, use cases, store and table mapping, all `internal` | SharedKernel, EF Core, other modules' `.Contracts` |
| `src/Modules/<Module>/Dispatch.Modules.<Module>.Contracts` | what other modules and services may see: integration events | nothing but .NET |
| `Dispatch.Api` | endpoints, platform features, `AppDbContext`, `Program.cs` | everything |

A module's types are `internal`, and `InternalsVisibleTo` opens them only to the host and the tests.
A module never references another module or the host. When Fleet needs something from Parcels,
it uses that module's contracts project (a public interface or an event), never its insides: the
fleet keeps its own list of each driver's open stops (`DriverStops`), filled from the parcels'
events, so suggesting a driver never reads the parcels' tables. That keeps
each module small enough to understand, and makes cutting one out into its own service a move rather
than a rewrite.

The platform pieces (sign-in, jobs, messaging, search, webhooks, notifications and the rest) stay in
the host: they serve every module. So do the endpoints and the message handlers, which use both
modules: `Features/Parcels`, `Features/Fleet`, `Features/Tracking` and `Features/Members`.

Both modules' tables are in the host's `AppDbContext` (one database, one migration history, one
outbox transaction), which implements `IFleetDbContext` and `IParcelsDbContext`. A module sees only
its own interface; the tables are still one schema, so a module boundary here is a code boundary,
not a data one.

## Add a module

1. Copy `src/Modules/Fleet` to `src/Modules/<Module>` and rename the projects and namespaces.
2. Add the projects to `Dispatch.slnx`, reference them from the Api project, and add a
   `COPY` line for each `.csproj` to the `Dockerfile`.
3. Give the module its own small context interface (like `IFleetDbContext`) and implement it on
   `AppDbContext`; its table mappings stay in the module.
4. Put the module's endpoints in `Dispatch.Api/Features/<Module>/` and register them in `Program.cs`.

The architecture tests find modules by name (`Dispatch.Modules.*`), so a new module is checked
without changing them.

## The tests that keep it that way

`tests/Dispatch.ArchitectureTests` reads each project's compiled references and fails when one
points the wrong way, for example Domain using EF Core, or a module using ASP.NET Core or another
module. The failure message names the reference (`~` stands for `Dispatch`) and says why the rule exists:

```text
~.Domain uses Microsoft.AspNetCore.Http.Abstractions. The domain holds the business rules and depends on nothing but .NET itself.
```

The rules are plain data at the top of each test class, so changing one is a reviewed code change.
The acceptance test of the template proves they bite: it adds an ASP.NET Core reference to the
innermost project and expects these tests to fail.

Only references that the compiled code actually uses count. A `PackageReference` nobody uses is not
caught here; `dotnet build` warnings and review catch those.
