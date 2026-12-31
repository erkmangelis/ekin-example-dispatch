extern alias worker;

using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Api.IntegrationTests;

public sealed class WorkerTests(ApiFactory api)
{
    [Fact]
    public async Task The_worker_runs_the_jobs_the_api_queues()
    {
        // A queue of its own, so the shared test app's server leaves this job alone.
        var queue = $"worker_{Guid.NewGuid():N}";
        using var company = await TestCompany.CreateAsync(api);
        await Trails.AddAsync(api.Services, company.NearDriverId, DateTimeOffset.UtcNow.AddMinutes(-5));
        var erase = new EraseTrail(company.NearDriverId, DateTimeOffset.UtcNow);

        // The API queues the job and runs no server, as it does when deployed with the worker.
        await using var queuing = api.WithWebHostBuilder(builder => builder.UseSetting("Jobs:Queue", queue));
        await queuing.Services.GetRequiredService<IJobQueue>()
            .EnqueueAsync<EraseTrailJob, EraseTrail>(erase, TestContext.Current.CancellationToken);

        await using var workerApp = new WorkerFactory(api, queue);
        using var client = workerApp.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", TestContext.Current.CancellationToken)).StatusCode);

        await Eventually.HoldsAsync(() => Trails.CountAsync(api.Services, company.NearDriverId), count => count == 0);
    }

    /// <summary>The worker, against the test API's database (and broker), on a job queue of its own.</summary>
    internal sealed class WorkerFactory(ApiFactory api, string queue) : WebApplicationFactory<worker::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:Default", api.ConnectionString);
            builder.UseSetting("Jobs:Queue", queue);
            builder.UseSetting("ConnectionStrings:Cache", api.CacheConnectionString);
            builder.UseSetting("ConnectionStrings:Messaging", api.BrokerConnectionString);
            builder.UseSetting("Jobs:PollIntervalSeconds", "1");
            // Hangfire keeps the retry filter in a static, so the worker's settings would replace the
            // test API's for every job in this process; keep them the same.
            builder.UseSetting("Jobs:MaxAttempts", "2");
            builder.UseSetting("Jobs:RetryDelaySeconds", "0");
            builder.ConfigureTestServices(ApiFactory.WithoutHangfireLogs);
        }
    }
}
