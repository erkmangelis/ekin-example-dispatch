using Hangfire;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Api.IntegrationTests;

public sealed class JobRestartTests(ApiFactory api)
{
    [Fact]
    public async Task A_queued_job_survives_a_restart_and_runs_afterwards()
    {
        // A queue of its own, so the shared test app's server leaves this job alone.
        var queue = $"restart_{Guid.NewGuid():N}";
        using var company = await TestCompany.CreateAsync(api);
        await Trails.AddAsync(api.Services, company.NearDriverId, DateTimeOffset.UtcNow.AddMinutes(-5));
        var erase = new EraseTrail(company.NearDriverId, DateTimeOffset.UtcNow);

        // An app that queues jobs without running them, then stops.
        string jobId;
        await using (var before = Restarted(queue, runServer: false))
        {
            jobId = await before.Services.GetRequiredService<IJobQueue>()
                .EnqueueAsync<EraseTrailJob, EraseTrail>(erase, TestContext.Current.CancellationToken);
        }

        // The app starts again, this time with a server for that queue.
        await using var after = Restarted(queue, runServer: true);
        var monitoring = after.Services.GetRequiredService<JobStorage>().GetMonitoringApi();
        await Eventually.HoldsAsync(() => Task.FromResult(monitoring.JobDetails(jobId).History[0].StateName), state => state == "Succeeded");
        Assert.Equal(0, await Trails.CountAsync(api.Services, company.NearDriverId));
    }

    private WebApplicationFactory<Program> Restarted(string queue, bool runServer) =>
        api.WithWebHostBuilder(builder => builder
            .UseSetting("Jobs:Queue", queue)
            .UseSetting("Jobs:RunServer", runServer ? "true" : "false"));
}
