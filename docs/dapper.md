# Hand-written SQL with Dapper

EF Core is the default for every query and every write. Reach for [Dapper](https://github.com/DapperLib/Dapper)
(Apache-2.0) only for a read path you have measured as hot, where EF's generated SQL or its
materialization costs too much: a large export, a dashboard aggregate, a report with window functions.

## Rules

- **Reads only.** Writes go through `AppDbContext`, so `AuditableEntityInterceptor` stamps record
  metadata, turns deletes into soft deletes and writes the audit history. SQL that writes skips all three.
- **Filter soft-deleted rows yourself.** EF adds `"DeletedAt" IS NULL` from the `SoftDelete` query
  filter; your SQL must say it.
- **Filter by owner yourself.** Every query a user reaches must have `"OwnerId" = @OwnerId`, just
  like `FleetStore`.
- **Parameters, never string building.** Values go in `@Name` parameters. Only identifiers you chose
  (a column from an allow-list, as `SortFields` does) may be put into the SQL text.
- **Use the context's connection.** `db.Database.GetDbConnection()` reuses the connection string,
  the pool and any open transaction. Do not open your own connection.
- **Keep a test** that compares the result with the same query through EF, so a model change that
  breaks the SQL fails the build instead of production.

## Setup

Add the package to `Directory.Packages.props` and the API project:

```xml
<PackageVersion Include="Dapper" Version="2.1.89" />
```

```xml
<PackageReference Include="Dapper" />
```

## Example: a fast count of open stops

Dispatch has no Dapper query yet: every read is EF Core, and the hot path (positions) is one
`ExecuteUpdate`. If the board's driver list ever needs a measured speed-up, the shape would be:

```csharp
internal sealed class StopCounts(AppDbContext db)
{
    private const string Sql = """
        SELECT "DriverId", count(*)::int AS "Stops"
        FROM "DriverStops"
        WHERE "DriverId" = ANY(@Drivers)
        GROUP BY "DriverId"
        """;

    private sealed record Row(Guid DriverId, int Stops);

    public async Task<Dictionary<Guid, int>> ForAsync(Guid[] drivers, CancellationToken cancellationToken)
    {
        DbConnection connection = db.Database.GetDbConnection();
        var rows = await connection.QueryAsync<Row>(new CommandDefinition(Sql, new { Drivers = drivers }, cancellationToken: cancellationToken));
        return rows.ToDictionary(row => row.DriverId, row => row.Stops);
    }
}
```

Register it with `builder.Services.AddScoped<StopCounts>();` and call it from an endpoint like
any other service. Dapper opens and closes the connection when it finds it closed.

Table and column names are the EF names: the `DbSet` property for tables and the property name for
columns, unless a configuration in `Data/` sets another. A migration that renames one breaks this SQL,
which is what the comparison test is for.
