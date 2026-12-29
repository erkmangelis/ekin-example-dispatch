using System.Net;
using System.Net.Http.Json;

namespace Dispatch.Api.IntegrationTests.Dispatch;

/// <summary>
/// Who may see and change what: a shop only its parcels, a dispatcher only their depot's, a driver
/// only their own stops. Another's answers 404; someone with no place in the company gets 403.
/// </summary>
public sealed class AccessTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_shop_cannot_read_or_cancel_another_shops_parcel()
    {
        using var ours = await TestCompany.CreateAsync(api);
        using var theirs = await TestCompany.CreateAsync(api);
        var parcel = await theirs.BookAsync();

        var read = await ours.Shop.Client.GetAsync($"/v1/shop/parcels/{parcel.Id}", Token);
        var cancel = await ours.Shop.Client.PostAsync($"/v1/shop/parcels/{parcel.Id}/cancel", null, Token);
        var list = await ours.Shop.Client.GetFromJsonAsync<PagedResult<ParcelResponse>>("/v1/shop/parcels", Token);

        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, cancel.StatusCode);
        Assert.DoesNotContain(list!.Items, item => item.Id == parcel.Id);
        var still = await theirs.Shop.Client.GetFromJsonAsync<ParcelDetailResponse>($"/v1/shop/parcels/{parcel.Id}", Token);
        Assert.Equal("Booked", still!.Parcel.Status);
    }

    [Fact]
    public async Task A_dispatcher_cannot_see_or_assign_another_depots_parcel()
    {
        using var ours = await TestCompany.CreateAsync(api);
        using var theirs = await TestCompany.CreateAsync(api);
        var parcel = await theirs.BookAsync();

        var read = await ours.Dispatcher.Client.GetAsync($"/v1/dispatch/parcels/{parcel.Id}", Token);
        var assign = await ours.Dispatcher.Client.PostAsJsonAsync($"/v1/dispatch/parcels/{parcel.Id}/assign", new { driverId = ours.NearDriverId }, Token);
        var nearest = await ours.Dispatcher.Client.GetAsync($"/v1/dispatch/parcels/{parcel.Id}/nearest-drivers", Token);
        var trail = await ours.Dispatcher.Client.GetAsync($"/v1/dispatch/drivers/{theirs.NearDriverId}/trail", Token);
        var board = await ours.Dispatcher.Client.GetFromJsonAsync<BoardResponse>("/v1/dispatch/board", Token);

        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, assign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, nearest.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, trail.StatusCode);
        Assert.DoesNotContain(board!.Unassigned, item => item.Id == parcel.Id);
        Assert.DoesNotContain(board.Drivers, driver => driver.Id == theirs.NearDriverId);
    }

    [Fact]
    public async Task A_driver_cannot_pick_up_or_deliver_another_drivers_parcel()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.AssignAsync(await company.BookAsync(), company.NearDriverId);

        var pickup = await company.FarDriver.Client.PostAsync($"/v1/driver/parcels/{parcel.Id}/pickup", null, Token);
        var deliver = await company.FarDriver.Client.PostAsJsonAsync($"/v1/driver/parcels/{parcel.Id}/deliver", new { receivedBy = "Someone" }, Token);
        var day = await company.FarDriver.Client.GetFromJsonAsync<DriverDayResponse>("/v1/driver", Token);

        Assert.Equal(HttpStatusCode.NotFound, pickup.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deliver.StatusCode);
        Assert.DoesNotContain(day!.Stops, stop => stop.Id == parcel.Id);
    }

    [Theory]
    [InlineData("GET", "/v1/dispatch/board")]
    [InlineData("GET", "/v1/driver")]
    [InlineData("POST", "/v1/driver/position")]
    [InlineData("GET", "/v1/shop/parcels")]
    [InlineData("GET", "/v1/shop")]
    public async Task Someone_the_company_never_added_gets_403(string method, string path)
    {
        var stranger = TestCompany.SignIn(api, $"stranger-{Guid.NewGuid():N}@example.test");
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { latitude = 52.37, longitude = 4.89 });
        }

        var response = await stranger.Client.SendAsync(request, Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        stranger.Client.Dispose();
    }

    [Theory]
    [InlineData("/v1/dispatch/board")]
    [InlineData("/v1/driver")]
    [InlineData("/v1/shop/parcels")]
    [InlineData("/v1/me/company")]
    public async Task Signed_out_callers_get_401(string path)
    {
        using var anonymous = api.CreateClient();

        var response = await anonymous.GetAsync(path, Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Each_role_sees_only_its_own_side()
    {
        using var company = await TestCompany.CreateAsync(api);

        var shopOnBoard = await company.Shop.Client.GetAsync("/v1/dispatch/board", Token);
        var driverOnShop = await company.NearDriver.Client.GetAsync("/v1/shop/parcels", Token);
        var dispatcherAsDriver = await company.Dispatcher.Client.GetAsync("/v1/driver", Token);

        Assert.Equal(HttpStatusCode.Forbidden, shopOnBoard.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, driverOnShop.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, dispatcherAsDriver.StatusCode);
    }

    [Fact]
    public async Task Only_company_admins_add_depots_and_people()
    {
        using var company = await TestCompany.CreateAsync(api);

        var response = await company.Dispatcher.Client.PostAsJsonAsync(
            $"/v1/admin/depots/{company.DepotId}/members",
            new { role = "dispatcher", name = "Me Again", email = $"me-{Guid.NewGuid():N}@example.test" },
            Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
