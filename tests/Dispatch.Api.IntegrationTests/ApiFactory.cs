using System.Net;
using System.Net.Sockets;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Hangfire;
using Hangfire.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;
using Wolverine;

[assembly: AssemblyFixture(typeof(Dispatch.Api.IntegrationTests.ApiFactory))]

namespace Dispatch.Api.IntegrationTests;

/// <summary>
/// One running API for the whole test assembly, in the Testing environment.
/// It owns a throwaway PostgreSQL container and applies the migrations once before the first test.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // The same image compose runs: PostgreSQL with PostGIS.
    private const string PostgresImage = "postgis/postgis:18-3.7-alpine";
    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder(PostgresImage).Build();

    // Valkey, the same Redis-compatible cache compose runs.
    private readonly RedisContainer _cache = new RedisBuilder("valkey/valkey:9.1.3-alpine").Build();

    internal string CacheConnectionString => _cache.GetConnectionString();

    // RabbitMQ, on a host port that stays the same when a test stops and starts it again.
    private readonly int _brokerPort = FreePort();
    private readonly RabbitMqContainer _broker;

    internal RabbitMqContainer Broker => _broker;

    internal string BrokerConnectionString => $"amqp://{RabbitMqBuilder.DefaultUsername}:{RabbitMqBuilder.DefaultPassword}@127.0.0.1:{_brokerPort}";

    internal const string MeilisearchKey = "test-meilisearch-master-key";

    // Meilisearch, the same search engine compose runs.
    private readonly IContainer _search = new ContainerBuilder("getmeili/meilisearch:v1.59")
        .WithEnvironment("MEILI_MASTER_KEY", MeilisearchKey)
        .WithEnvironment("MEILI_NO_ANALYTICS", "true")
        .WithPortBinding(7700, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(7700).ForPath("/health")))
        .Build();

    internal string MeilisearchUrl => $"http://{_search.Hostname}:{_search.GetMappedPublicPort(7700)}";

    internal string ConnectionString => _database.GetConnectionString();

    /// <summary>Plays every webhook subscriber: outgoing deliveries land here instead of on the network.</summary>
    public WebhookReceiver Subscribers { get; } = new();

    /// <summary>What the test handler of incoming webhooks was given.</summary>
    public HandledWebhooks HandledWebhooks { get; } = new();

    // Set once this app is up. Apps that tests start from it (WithWebHostBuilder) then run no
    // background workers of their own (see WithoutDeliveryLoops and Jobs:RunServer), so they never
    // claim this app's work and stop in the middle of it, leaving it leased until the claim expires.
    private bool _started;

    public ApiFactory() =>
        _broker = new RabbitMqBuilder("rabbitmq:4.2-management-alpine").WithPortBinding(_brokerPort, RabbitMqBuilder.RabbitMqPort).Build();

    private readonly Lock _deriving = new();

    // WebApplicationFactory keeps the apps started from it in a plain List, which test classes running
    // in parallel can corrupt by adding at once; a null left in it then fails DisposeAsync at the end.
    public new WebApplicationFactory<Program> WithWebHostBuilder(Action<IWebHostBuilder> configuration)
    {
        lock (_deriving)
        {
            return base.WithWebHostBuilder(configuration);
        }
    }

    public FakeLogCollector Logs => Services.GetFakeLogCollector();

    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync();
        await _search.StartAsync();
        await _broker.StartAsync();
        await _cache.StartAsync();

        // Starts the host, which applies the migrations.
        _ = Server;
        _started = true;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
        await _search.DisposeAsync();
        await _broker.DisposeAsync();
        await _cache.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("RateLimiting:Enabled", "false");
        builder.UseSetting("Api:UseHttpsRedirection", "false");
        builder.UseSetting("ConnectionStrings:Default", _database.GetConnectionString());
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("ConnectionStrings:Cache", _cache.GetConnectionString());
        builder.UseSetting("OutboundHttp:Meilisearch:BaseAddress", MeilisearchUrl);
        builder.UseSetting("OutboundHttp:Meilisearch:AllowHttp", "true");
        builder.UseSetting("Search:Meilisearch:Key", MeilisearchKey);
        builder.UseSetting("Search:Meilisearch:SyncIntervalSeconds", "1");
        builder.UseSetting("ConnectionStrings:Messaging", BrokerConnectionString);
        builder.UseSetting("Messaging:PickupDueSeconds", MessagingTests.PickupDueSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Tracking:LinkKey", "test-only-key-for-tracking-links-0123456789");
        builder.UseSetting("Tracking:PublicBaseUrl", "https://dispatch.example.test");
        builder.UseSetting("Jobs:MaxAttempts", "2");
        builder.UseSetting("Jobs:RetryDelaySeconds", "0");
        builder.UseSetting("Jobs:Dashboard", "true");
        builder.UseSetting("Jobs:PollIntervalSeconds", "1");
        builder.UseSetting("Jobs:RunServer", _started ? "false" : "true");
        builder.UseSetting("Oidc:Authority", TestTokens.Issuer);
        builder.UseSetting("Oidc:Audience", TestTokens.Audience);
        builder.UseSetting($"Webhooks:Incoming:Sources:{IncomingWebhookTests.Source}:Secrets:0", IncomingWebhookTests.Secret);
        builder.UseSetting($"Webhooks:Incoming:Sources:{IncomingWebhookTests.UnhandledSource}:Secrets:0", IncomingWebhookTests.Secret);
        builder.UseSetting("Webhooks:Incoming:ProcessIntervalSeconds", "1");
        builder.UseSetting("Webhooks:Outgoing:DispatchIntervalSeconds", "1");
        // Every retry after a second, so tests that fail on purpose finish quickly.
        for (var index = 0; index < 6; index++)
        {
            builder.UseSetting($"Webhooks:Incoming:RetryDelaysSeconds:{index}", "1");
            builder.UseSetting($"Webhooks:Outgoing:RetryDelaysSeconds:{index}", "1");
        }

        builder.UseSetting("Notifications:DispatchIntervalSeconds", "1");
        builder.UseSetting("Notifications:Push:Transport", "Log");
        builder.UseSetting("Notifications:Sms:Transport", "Log");
        for (var index = 0; index < 4; index++)
        {
            builder.UseSetting($"Notifications:RetryDelaysSeconds:{index}", "1");
        }

        builder.ConfigureLogging(logging => logging.AddFakeLogging());
        builder.ConfigureTestServices(services =>
        {
            // One node: no leader election between test apps, so the app starts quickly.
            services.RunWolverineInSoloMode();
            if (_started)
            {
                // Apps a test starts next to the shared one leave the broker's messages, and the inbox,
                // outbox and scheduled messages in the shared database, to it. Otherwise both apps would
                // recover and handle the same stored messages.
                // Not solo mode either: every solo app is node 1, and one starting or stopping hands back
                // every stored message node 1 owns, the shared app's included, which then runs twice.
                // This mode registers no node and keeps only the outbox; the shared app sends what it holds.
                services.DisableAllExternalWolverineTransports();
                services.ConfigureWolverine(options =>
                {
                    options.Durability.Mode = DurabilityMode.ServerlessWithOutbox;
                    options.Durability.DurabilityAgentEnabled = false;
                });
            }
            services.AddScoped<FlakyJob>();
            // Sees every app event the listeners get, for the outbox tests.
            services.AddSingleton<RecordingSink>();
            services.AddSingleton<IAppEventSink>(provider => provider.GetRequiredService<RecordingSink>());
            WithoutHangfireLogs(services);
            if (_started)
            {
                WithoutDeliveryLoops(services);
            }
            services.AddHttpClient(WebhookDispatcher.ClientName).ConfigurePrimaryHttpMessageHandler(() => new WebhookReceiver.Handler(Subscribers));
            services.AddSingleton(HandledWebhooks);
            services.AddIncomingWebhookHandler<RecordingWebhookHandler>(IncomingWebhookTests.Source);
            // Trust the test signing key instead of fetching the provider's metadata.
            services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Configuration = new OpenIdConnectConfiguration { Issuer = TestTokens.Issuer };
                options.Configuration.SigningKeys.Add(TestTokens.SigningKey);
            });
        });
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Removes the loops that claim outbox rows, for apps a test starts next to the shared one.</summary>
    private static void WithoutDeliveryLoops(IServiceCollection services)
    {
        Type[] loops =
        [
            typeof(WebhookDispatchLoop),
            typeof(IncomingWebhookLoop),
            typeof(NotificationDispatchLoop),
            typeof(MeilisearchSyncLoop),
        ];
        foreach (var loop in services.Where(service => service.ServiceType == typeof(IHostedService) && loops.Contains(service.ImplementationType)).ToList())
        {
            services.Remove(loop);
        }
    }

    /// <summary>
    /// Hangfire logs through a static that every app it starts replaces. An app a test starts would
    /// leave it on a disposed logger when it stops, so tests leave Hangfire's logs out.
    /// </summary>
    internal static void WithoutHangfireLogs(IServiceCollection services)
    {
        var hangfire = services.Single(service => service.ServiceType == typeof(IGlobalConfiguration));
        services.Replace(ServiceDescriptor.Singleton<IGlobalConfiguration>(provider =>
        {
            var configuration = (IGlobalConfiguration)hangfire.ImplementationFactory!(provider);
            configuration.UseLogProvider(new AspNetCoreLogProvider(NullLoggerFactory.Instance));
            return configuration;
        }));
    }
}
