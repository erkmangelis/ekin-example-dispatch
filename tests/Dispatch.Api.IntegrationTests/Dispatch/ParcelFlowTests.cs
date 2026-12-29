using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Dispatch.Api.IntegrationTests.Dispatch;

/// <summary>A parcel's whole life through the API: booked by a shop, assigned, picked up, delivered.</summary>
public sealed class ParcelFlowTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_parcel_goes_from_booked_to_delivered_and_its_timeline_says_so()
    {
        using var company = await TestCompany.CreateAsync(api);
        var booked = await company.BookAsync();
        Assert.Equal("Booked", booked.Status);
        Assert.StartsWith("https://dispatch.example.test/track/DSP-", booked.TrackingUrl, StringComparison.Ordinal);

        var board = await company.Dispatcher.Client.GetFromJsonAsync<BoardResponse>("/v1/dispatch/board", Token);
        Assert.Contains(board!.Unassigned, parcel => parcel.Id == booked.Id);

        var assigned = await company.AssignAsync(booked, company.NearDriverId);
        Assert.Equal(("Assigned", company.NearDriverId), (assigned.Status, assigned.DriverId));
        await PostAsync(company.NearDriver, $"/v1/driver/parcels/{booked.Id}/pickup", null, HttpStatusCode.OK);
        await PostAsync(company.NearDriver, $"/v1/driver/parcels/{booked.Id}/deliver", new { receivedBy = "Neighbour at 265" }, HttpStatusCode.OK);

        var detail = await company.Shop.Client.GetFromJsonAsync<ParcelDetailResponse>($"/v1/shop/parcels/{booked.Id}", Token);
        Assert.Equal("Delivered", detail!.Parcel.Status);
        Assert.Equal("Neighbour at 265", detail.Parcel.ReceivedBy);
        Assert.Equal(["Booked", "Assigned", "PickedUp", "Delivered"], detail.Timeline.Select(entry => entry.Status));
    }

    [Fact]
    public async Task A_failed_delivery_keeps_the_reason()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.AssignAsync(await company.BookAsync(), company.NearDriverId);
        await PostAsync(company.NearDriver, $"/v1/driver/parcels/{parcel.Id}/pickup", null, HttpStatusCode.OK);

        var failed = await PostAsync(company.NearDriver, $"/v1/driver/parcels/{parcel.Id}/fail", new { reason = "Nobody home, no safe place" }, HttpStatusCode.OK);

        Assert.Equal(("Failed", "Nobody home, no safe place"), (failed.GetProperty("status").GetString(), failed.GetProperty("failureReason").GetString()));
    }

    [Fact]
    public async Task Steps_out_of_order_answer_409_with_a_code()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.BookAsync();

        var response = await company.NearDriver.Client.PostAsync($"/v1/driver/parcels/{parcel.Id}/pickup", null, Token);

        // Not assigned to anyone, so not this driver's: not found rather than a hint that it exists.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await company.AssignAsync(parcel, company.NearDriverId);
        var deliverTooSoon = await company.NearDriver.Client.PostAsJsonAsync($"/v1/driver/parcels/{parcel.Id}/deliver", new { receivedBy = "Anna" }, Token);
        Assert.Equal(HttpStatusCode.Conflict, deliverTooSoon.StatusCode);
        var problem = await deliverTooSoon.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.Equal("parcel_wrong_status", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Assigning_from_an_old_version_answers_409_so_two_dispatchers_never_overwrite_each_other()
    {
        using var company = await TestCompany.CreateAsync(api);
        var booked = await company.BookAsync();
        await company.AssignAsync(booked, company.NearDriverId);

        // The second dispatcher still has the version from before the first assignment.
        var response = await company.Dispatcher.Client.PostAsJsonAsync($"/v1/dispatch/parcels/{booked.Id}/assign", new { driverId = company.FarDriverId, version = booked.Version }, Token);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.Equal("parcel_stale", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_driver_of_another_depot_cannot_be_assigned()
    {
        using var company = await TestCompany.CreateAsync(api);
        using var other = await TestCompany.CreateAsync(api);
        var parcel = await company.BookAsync();

        var response = await company.Dispatcher.Client.PostAsJsonAsync($"/v1/dispatch/parcels/{parcel.Id}/assign", new { driverId = other.NearDriverId }, Token);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task The_nearest_drivers_are_suggested_closest_first_from_the_shop()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.BookAsync();

        var nearest = (await company.Dispatcher.Client.GetFromJsonAsync<List<NearbyDriverResponse>>($"/v1/dispatch/parcels/{parcel.Id}/nearest-drivers", Token))!;

        // The shop is about 2.3 km from the depot; the "far" driver waits about 1.3 km from it.
        Assert.Equal([company.FarDriverId, company.NearDriverId], nearest.Select(row => row.Driver.Id));
        Assert.True(nearest[0].DistanceMetres < nearest[1].DistanceMetres);
        Assert.InRange(nearest[0].DistanceMetres, 100, 2000);
    }

    [Fact]
    public async Task Off_shift_drivers_are_not_suggested()
    {
        using var company = await TestCompany.CreateAsync(api);
        await PostAsync(company.FarDriver, "/v1/driver/shift", new { onShift = false }, HttpStatusCode.OK);
        var parcel = await company.BookAsync();

        var nearest = await company.Dispatcher.Client.GetFromJsonAsync<List<NearbyDriverResponse>>($"/v1/dispatch/parcels/{parcel.Id}/nearest-drivers", Token);

        Assert.Equal([company.NearDriverId], nearest!.Select(row => row.Driver.Id));
    }

    [Fact]
    public async Task Booking_again_with_the_same_reference_returns_the_first_parcel()
    {
        using var company = await TestCompany.CreateAsync(api);
        var first = await company.Shop.Client.PostAsJsonAsync("/v1/shop/parcels", TestCompany.Booking(reference: "ORDER-1042"), Token);
        var again = await company.Shop.Client.PostAsJsonAsync("/v1/shop/parcels", TestCompany.Booking(reference: "ORDER-1042"), Token);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(
            (await first.Content.ReadFromJsonAsync<ParcelResponse>(Token))!.Id,
            (await again.Content.ReadFromJsonAsync<ParcelResponse>(Token))!.Id);
    }

    [Fact]
    public async Task A_shop_cancels_until_pickup_and_not_after()
    {
        using var company = await TestCompany.CreateAsync(api);
        var early = await company.BookAsync();
        var late = await company.AssignAsync(await company.BookAsync("Bram Hendriks"), company.NearDriverId);
        await PostAsync(company.NearDriver, $"/v1/driver/parcels/{late.Id}/pickup", null, HttpStatusCode.OK);

        await PostAsync(company.Shop, $"/v1/shop/parcels/{early.Id}/cancel", null, HttpStatusCode.OK);
        await PostAsync(company.Shop, $"/v1/shop/parcels/{late.Id}/cancel", null, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_driver_who_ends_a_shift_with_parcels_alerts_the_dispatcher()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.AssignAsync(await company.BookAsync(), company.NearDriverId);
        await PostAsync(company.NearDriver, $"/v1/driver/parcels/{parcel.Id}/pickup", null, HttpStatusCode.OK);
        await Eventually.HoldsAsync(() => OpenStopsAsync(company), stops => stops == 1);

        await PostAsync(company.NearDriver, "/v1/driver/shift", new { onShift = false }, HttpStatusCode.OK);

        await Eventually.HoldsAsync(() => TestCompany.NotificationsAsync(company.Dispatcher, NotificationTypes.ShiftEndedWithStops), found => found.Count == 1);
    }

    [Fact]
    public async Task The_driver_is_told_about_a_new_parcel()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.AssignAsync(await company.BookAsync(), company.NearDriverId);

        var told = await Eventually.HoldsAsync(() => TestCompany.NotificationsAsync(company.NearDriver, NotificationTypes.ParcelAssigned), found => found.Count == 1);

        Assert.Contains(parcel.TrackingCode, told[0].Title, StringComparison.Ordinal);
        Assert.Empty(await TestCompany.NotificationsAsync(company.FarDriver, NotificationTypes.ParcelAssigned));
    }

    private static async Task<int> OpenStopsAsync(TestCompany company)
    {
        var drivers = await company.Dispatcher.Client.GetFromJsonAsync<List<DriverResponse>>("/v1/dispatch/drivers", Token);
        return drivers!.Single(driver => driver.Id == company.NearDriverId).OpenStops;
    }

    private static async Task<JsonElement> PostAsync(TestUser user, string path, object? body, HttpStatusCode expected)
    {
        using var response = body is null ? await user.Client.PostAsync(path, null, Token) : await user.Client.PostAsJsonAsync(path, body, Token);
        Assert.Equal(expected, response.StatusCode);
        return response.Content.Headers.ContentLength is 0 ? default : await response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }
}
