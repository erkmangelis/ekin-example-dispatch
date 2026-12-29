using System.Net;
using System.Net.Http.Json;
using Dispatch.Api.IntegrationTests.Caching;

namespace Dispatch.Api.IntegrationTests.Dispatch;

/// <summary>The recipient's tracking page: no account, the link's key is the only way in.</summary>
public sealed class TrackingTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_link_shows_the_parcel_without_the_recipients_phone()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.BookAsync();
        using var visitor = api.CreateClient();

        var response = await visitor.GetAsync(CachingTests.TrackingPath(parcel), Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Token);
        Assert.Contains(parcel.TrackingCode, body, StringComparison.Ordinal);
        Assert.DoesNotContain(parcel.RecipientPhone, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_code_alone_or_another_parcels_key_is_not_found()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.BookAsync();
        var other = await company.BookAsync("Bram Hendriks");
        using var visitor = api.CreateClient();
        var otherKey = new Uri(other.TrackingUrl).Query;

        var withOthersKey = await visitor.GetAsync($"/v1/track/{parcel.TrackingCode}{otherKey}", Token);
        var unknown = await visitor.GetAsync($"/v1/track/DSP-ZZZZZZ{otherKey}", Token);

        Assert.Equal(HttpStatusCode.NotFound, withOthersKey.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task The_driver_shows_by_first_name_and_only_their_position_while_on_the_way()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.AssignAsync(await company.BookAsync(), company.NearDriverId);
        using var visitor = api.CreateClient();

        var assigned = await visitor.GetFromJsonAsync<TrackingResponse>(CachingTests.TrackingPath(parcel), Token);
        (await company.NearDriver.Client.PostAsync($"/v1/driver/parcels/{parcel.Id}/pickup", null, Token)).EnsureSuccessStatusCode();
        var onTheWay = await visitor.GetFromJsonAsync<TrackingResponse>(CachingTests.TrackingPath(parcel), Token);

        Assert.Equal("Sam", assigned!.Driver!.FirstName);
        Assert.Null(assigned.Driver.Position);
        Assert.Equal("PickedUp", onTheWay!.Status);
        Assert.NotNull(onTheWay.Driver!.Position);
    }
}
