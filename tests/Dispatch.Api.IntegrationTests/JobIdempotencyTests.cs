using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Api.IntegrationTests;

public sealed class JobIdempotencyTests(ApiFactory api)
{
    [Fact]
    public async Task Running_an_erase_again_has_no_effect_on_points_reported_since()
    {
        using var company = await TestCompany.CreateAsync(api);
        var now = DateTimeOffset.UtcNow;
        await Trails.AddAsync(api.Services, company.NearDriverId, now.AddMinutes(-5));
        var erase = new EraseTrail(company.NearDriverId, now);
        await RunAsync(erase);
        await Trails.AddAsync(api.Services, company.NearDriverId, now.AddMinutes(1));

        // A second delivery of the same job, as after a crash or a retry.
        await RunAsync(erase);

        Assert.Equal(1, await Trails.CountAsync(api.Services, company.NearDriverId));
    }

    [Fact]
    public async Task A_run_that_throws_leaves_the_key_free_so_a_retry_runs_the_work()
    {
        var key = Guid.NewGuid().ToString();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RunOnceAsync(key, _ => throw new InvalidOperationException("Broken on purpose.")));
        var retried = await RunOnceAsync(key, _ => Task.CompletedTask);
        var repeated = await RunOnceAsync(key, _ => Task.CompletedTask);

        Assert.True(retried);
        Assert.False(repeated);
    }

    private async Task RunAsync(EraseTrail erase)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<EraseTrailJob>().RunAsync(erase, TestContext.Current.CancellationToken);
    }

    private async Task<bool> RunOnceAsync(string key, Func<CancellationToken, Task> work)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<JobIdempotency>().RunOnceAsync("test", key, work, TestContext.Current.CancellationToken);
    }
}
