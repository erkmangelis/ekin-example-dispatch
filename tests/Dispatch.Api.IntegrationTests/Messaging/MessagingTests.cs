using System.Net.Http.Json;

namespace Dispatch.Api.IntegrationTests.Messaging;

/// <summary>
/// Integration events through RabbitMQ, the transactional outbox and the pickup saga. One class,
/// so its tests run one after another: one of them stops the broker.
/// </summary>
public sealed class MessagingTests(ApiFactory api)
{
    /// <summary>How long the tests' pickup watch waits, set in <see cref="ApiFactory"/>.</summary>
    internal const int PickupDueSeconds = 3;

    [Fact]
    public async Task A_parcel_nobody_picks_up_in_time_tells_the_dispatcher()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.AssignAsync(await company.BookAsync(), company.NearDriverId);

        // ParcelAssigned went out through the broker and came back to start the saga, whose timer then ran out.
        var overdue = await Eventually.HoldsAsync(() => OverdueAsync(company, parcel), found => found.Count > 0);
        Assert.Single(overdue);
    }

    [Fact]
    public async Task A_parcel_picked_up_in_time_ends_the_watch()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.AssignAsync(await company.BookAsync(), company.NearDriverId);
        var picked = await company.NearDriver.Client.PostAsync($"/v1/driver/parcels/{parcel.Id}/pickup", null, TestContext.Current.CancellationToken);
        picked.EnsureSuccessStatusCode();

        // A parcel assigned after it comes due first, so by then this one's timer has run out too.
        var later = await company.AssignAsync(await company.BookAsync("Bram Hendriks"), company.FarDriverId);
        await Eventually.HoldsAsync(() => OverdueAsync(company, later), found => found.Count > 0);
        Assert.Empty(await OverdueAsync(company, parcel));
    }

    [Fact]
    public async Task The_drivers_stop_list_follows_the_parcels_events()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.AssignAsync(await company.BookAsync(), company.NearDriverId);

        await Eventually.HoldsAsync(() => OpenStopsAsync(company, company.NearDriverId), stops => stops == 1);
        var moved = await company.AssignAsync(parcel, company.FarDriverId);
        await Eventually.HoldsAsync(() => OpenStopsAsync(company, company.FarDriverId), stops => stops == 1);
        Assert.Equal(0, await OpenStopsAsync(company, company.NearDriverId));
        Assert.Equal(company.FarDriverId, moved.DriverId);
    }

    [Fact]
    public async Task An_event_waits_in_the_outbox_while_the_broker_is_down()
    {
        using var company = await TestCompany.CreateAsync(api);
        await api.Broker.StopAsync(TestContext.Current.CancellationToken);
        ParcelResponse parcel;
        try
        {
            // The API keeps working: the event is saved with the parcel and waits to be sent.
            parcel = await company.AssignAsync(await company.BookAsync(), company.NearDriverId);
            await Task.Delay(TimeSpan.FromSeconds(PickupDueSeconds + 1), TestContext.Current.CancellationToken);
            Assert.Empty(await OverdueAsync(company, parcel));
        }
        finally
        {
            await api.Broker.StartAsync(TestContext.Current.CancellationToken);
        }

        // Once the broker is back, the outbox sends it and the saga runs as usual.
        await Eventually.HoldsAsync(() => OverdueAsync(company, parcel), found => found.Count > 0);
    }

    private static async Task<List<NotificationResponse>> OverdueAsync(TestCompany company, ParcelResponse parcel) =>
        [.. (await TestCompany.NotificationsAsync(company.Dispatcher, NotificationTypes.PickupOverdue)).Where(notification => notification.Title.Contains(parcel.TrackingCode, StringComparison.Ordinal))];

    private static async Task<int> OpenStopsAsync(TestCompany company, Guid driverId)
    {
        var drivers = await company.Dispatcher.Client.GetFromJsonAsync<List<DriverResponse>>("/v1/dispatch/drivers", TestContext.Current.CancellationToken);
        return drivers!.Single(driver => driver.Id == driverId).OpenStops;
    }
}
