using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Api.IntegrationTests.Caching;

/// <summary>The public tracking page reads through HybridCache (Valkey as the shared level); OpenAPI is output cached.</summary>
public sealed class CachingTests(ApiFactory api)
{
    [Fact]
    public async Task A_tracked_parcel_is_served_from_the_cache()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.BookAsync();
        using var visitor = api.CreateClient();
        await visitor.GetFromJsonAsync<TrackingResponse>(TrackingPath(parcel), TestContext.Current.CancellationToken);

        // Changed behind the service's back, so nothing removes the cached copy.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Parcels.Where(row => row.Id == parcel.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.RecipientName, "Changed behind its back"), TestContext.Current.CancellationToken);
        }

        var read = await visitor.GetFromJsonAsync<TrackingResponse>(TrackingPath(parcel), TestContext.Current.CancellationToken);
        Assert.Equal(parcel.RecipientName, read!.RecipientName);
    }

    [Fact]
    public async Task A_change_through_the_service_is_tracked_at_once()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.BookAsync();
        using var visitor = api.CreateClient();
        await visitor.GetFromJsonAsync<TrackingResponse>(TrackingPath(parcel), TestContext.Current.CancellationToken);

        (await company.Shop.Client.PostAsync($"/v1/shop/parcels/{parcel.Id}/cancel", null, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var read = await visitor.GetFromJsonAsync<TrackingResponse>(TrackingPath(parcel), TestContext.Current.CancellationToken);
        Assert.Equal("Cancelled", read!.Status);
    }

    [Fact]
    public async Task A_cached_answer_still_needs_the_right_key()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.BookAsync();
        using var visitor = api.CreateClient();
        await visitor.GetFromJsonAsync<TrackingResponse>(TrackingPath(parcel), TestContext.Current.CancellationToken);

        var wrongKey = await visitor.GetAsync($"/v1/track/{parcel.TrackingCode}?key=AAAAAAAAAAAAAAAAAAAAAA", TestContext.Current.CancellationToken);
        var noKey = await visitor.GetAsync($"/v1/track/{parcel.TrackingCode}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, wrongKey.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, noKey.StatusCode);
    }

    [Fact]
    public async Task The_openapi_document_is_output_cached()
    {
        await using var factory = api.WithWebHostBuilder(builder => builder.UseSetting("Api:ExposeOpenApi", "true"));
        using var client = factory.CreateClient();

        var first = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);
        var second = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        first.EnsureSuccessStatusCode();
        Assert.Null(first.Headers.Age);
        // Age is set only on a response served from the output cache.
        Assert.NotNull(second.Headers.Age);
        Assert.Equal(await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>The API path behind the parcel's tracking link: the same code and key.</summary>
    internal static string TrackingPath(ParcelResponse parcel)
    {
        var link = new Uri(parcel.TrackingUrl);
        return $"/v1/track/{parcel.TrackingCode}{link.Query}";
    }
}
