// Local development with .NET Aspire: `dotnet run --project src/Dispatch.AppHost` starts everything
// below and opens the Aspire dashboard with their logs, traces and metrics. See docs/aspire.md.
var builder = DistributedApplication.CreateBuilder(args);

// The resource is named after the connection string the apps read (ConnectionStrings:Default).
// PostgreSQL with PostGIS, as in compose.
var database = builder.AddPostgres("postgres")
    .WithImage("postgis/postgis", "18-3.7-alpine")
    .WithDataVolume()
    .AddDatabase("Default", databaseName: "app");

// Valkey, as in compose; named after the connection string the apps read (ConnectionStrings:Cache).
var cache = builder.AddValkey("Cache");

// RabbitMQ with its management UI, as in compose; named after the connection string the API reads
// (ConnectionStrings:Messaging).
var broker = builder.AddRabbitMQ("Messaging")
    .WithManagementPlugin();

// Meilisearch, as in compose. Aspire makes up the master key and hands it to the API.
var searchKey = ParameterResourceBuilderExtensions.CreateDefaultPasswordParameter(builder, "search-key", special: false);
var search = builder.AddContainer("search", "getmeili/meilisearch", "v1.59")
    .WithEnvironment("MEILI_MASTER_KEY", searchKey)
    .WithEnvironment("MEILI_NO_ANALYTICS", "true")
    .WithHttpEndpoint(targetPort: 7700, name: "http")
    .WithVolume("dispatch-search", "/meili_data")
    .WithHttpHealthCheck("/health");

// In Development the API applies migrations when it starts.
var api = builder.AddDotnetProject("api", "../Dispatch.Api/Dispatch.Api.csproj")
    .WithReference(database)
    .WaitFor(database)
    .WithReference(cache)
    .WaitFor(cache)
    .WithReference(broker)
    .WaitFor(broker)
    .WithEnvironment("OutboundHttp__Meilisearch__BaseAddress", search.GetEndpoint("http"))
    .WithEnvironment("Search__Meilisearch__Key", searchKey)
    .WaitFor(search)
    .WithHttpHealthCheck("/health/ready");

builder.AddDotnetProject("worker", "../Dispatch.Worker/Dispatch.Worker.csproj")
    .WithReference(database)
    .WithReference(cache)
    .WithReference(broker)
    .WaitFor(api);

await builder.Build().RunAsync();
