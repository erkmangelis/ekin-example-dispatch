using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Dispatch.Api.IntegrationTests;

public sealed class FeatureFlagTests(ApiFactory api)
{
    [Fact]
    public async Task Driver_trails_are_on_by_default()
    {
        using var company = await TestCompany.CreateAsync(api);

        var response = await company.Dispatcher.Client.GetAsync($"/v1/dispatch/drivers/{company.NearDriverId}/trail", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Turning_the_flag_off_hides_the_trails()
    {
        using var company = await TestCompany.CreateAsync(api);
        await using var factory = api.WithWebHostBuilder(builder => builder.UseSetting($"FeatureManagement:{FeatureFlags.DriverTrails}", "false"));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", company.Dispatcher.AccessToken);

        var response = await client.GetAsync($"/v1/dispatch/drivers/{company.NearDriverId}/trail", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Without_trails_the_board_still_works()
    {
        using var company = await TestCompany.CreateAsync(api);
        await using WebApplicationFactory<Program> factory = api.WithWebHostBuilder(builder => builder.UseSetting($"FeatureManagement:{FeatureFlags.DriverTrails}", "false"));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", company.Dispatcher.AccessToken);

        var response = await client.GetAsync("/v1/dispatch/board", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
