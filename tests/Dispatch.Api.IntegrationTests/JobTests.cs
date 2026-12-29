using System.Net;
using System.Net.Http.Json;
using Hangfire;
using Hangfire.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Api.IntegrationTests;

/// <summary>A driver erasing their trail is a queued job; dropping old trails is a recurring one.</summary>
public sealed class JobTests(ApiFactory api)
{
    [Fact]
    public async Task Erasing_my_trail_answers_202_and_a_background_job_erases_only_mine()
    {
        using var company = await TestCompany.CreateAsync(api);
        var now = DateTimeOffset.UtcNow;
        await Trails.AddAsync(api.Services, company.NearDriverId, now.AddMinutes(-10), now.AddMinutes(-5));
        await Trails.AddAsync(api.Services, company.FarDriverId, now.AddMinutes(-10));

        var response = await company.NearDriver.Client.PostAsync("/v1/driver/trail/erase", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = await response.Content.ReadFromJsonAsync<EraseTrailResponse>(TestContext.Current.CancellationToken);
        Assert.False(string.IsNullOrEmpty(accepted!.JobId));
        await Eventually.HoldsAsync(() => Trails.CountAsync(api.Services, company.NearDriverId), count => count == 0);
        Assert.Equal(1, await Trails.CountAsync(api.Services, company.FarDriverId));
    }

    [Fact]
    public async Task Only_drivers_erase_trails()
    {
        using var company = await TestCompany.CreateAsync(api);

        var response = await company.Shop.Client.PostAsync("/v1/driver/trail/erase", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Trimming_drops_only_points_older_than_the_trail_keeps()
    {
        using var company = await TestCompany.CreateAsync(api);
        var now = DateTimeOffset.UtcNow;
        await Trails.AddAsync(api.Services, company.NearDriverId, now.AddDays(-FleetLimits.TrailDays - 1), now.AddHours(-1));

        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TrimTrailsJob>().RunAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(1, await Trails.CountAsync(api.Services, company.NearDriverId));
    }

    [Fact]
    public void The_trim_job_is_scheduled_in_hangfire()
    {
        using var connection = api.Services.GetRequiredService<JobStorage>().GetConnection();

        Assert.Contains(connection.GetRecurringJobs(), job => job.Id == TrimTrailsJob.Name && job.Cron == TrimTrailsJob.Cron);
    }
}
