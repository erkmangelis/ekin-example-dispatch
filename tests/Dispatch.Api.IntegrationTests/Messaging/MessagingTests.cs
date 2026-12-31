extern alias worker;

using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.EntityFrameworkCore;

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

    // A type no webhook subscription or search case knows, so only the recording sink takes notice.
    private const string OutboxTestType = "test.outbox";

    [Fact]
    public async Task App_events_published_through_the_outbox_reach_the_listeners_with_their_data()
    {
        var depotId = Guid.NewGuid();
        var data = new ParcelAppEvent(
            new ParcelWebhookData(Guid.NewGuid(), "DSP-OUTBOX", "Booked", Guid.NewGuid(), null, "Anna de Boer", "Damrak 1, Amsterdam", null, null, null, DateTimeOffset.UtcNow),
            depotId,
            "Outbox shop");

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var outbox = scope.ServiceProvider.GetRequiredService<IDbContextOutbox<AppDbContext>>();
            await using var transaction = await outbox.DbContext.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
            await scope.ServiceProvider.GetRequiredService<AppEvents>().PublishAsync(outbox, new AppEvent(OutboxTestType, null, data));
            await outbox.SaveChangesAndFlushMessagesAsync(TestContext.Current.CancellationToken);
        }

        // Saved in the transaction, handed out after the commit by the local handler, as the app's own type.
        var seen = await Eventually.HoldsAsync(
            () => Task.FromResult(api.Services.GetRequiredService<RecordingSink>().Events),
            events => events.Any(item => item.Data is ParcelAppEvent parcel && parcel.DepotId == depotId));
        var parcel = Assert.IsType<ParcelAppEvent>(seen.First(item => item.Data is ParcelAppEvent found && found.DepotId == depotId).Data);
        Assert.Equal(data, parcel);
    }

    [Fact]
    public async Task The_worker_ends_silent_shifts_and_the_api_tells_the_dispatcher()
    {
        using var company = await TestCompany.CreateAsync(api);
        await company.AssignAsync(await company.BookAsync(), company.NearDriverId);
        await Eventually.HoldsAsync(() => OpenStopsAsync(company, company.NearDriverId), stops => stops == 1);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var silentSince = DateTimeOffset.UtcNow - EndSilentShiftsJob.SilentFor - TimeSpan.FromMinutes(5);
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Drivers
                .Where(driver => driver.Id == company.NearDriverId)
                .ExecuteUpdateAsync(set => set.SetProperty(driver => driver.LastSeenAt, silentSince), TestContext.Current.CancellationToken);
        }

        // The job runs in the worker, which only sends: DriverShiftEnded goes through its outbox to the API.
        await using var workerApp = new WorkerTests.WorkerFactory(api, $"worker_{Guid.NewGuid():N}");
        await using (var scope = workerApp.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<EndSilentShiftsJob>().RunAsync(TestContext.Current.CancellationToken);
        }

        var told = await Eventually.HoldsAsync(
            () => TestCompany.NotificationsAsync(company.Dispatcher, NotificationTypes.ShiftEndedWithStops),
            found => found.Count > 0);
        Assert.Contains("phone went quiet", Assert.Single(told).Body, StringComparison.Ordinal);
    }

    private static async Task<int> OpenStopsAsync(TestCompany company, Guid driverId)
    {
        var drivers = await company.Dispatcher.Client.GetFromJsonAsync<List<DriverResponse>>("/v1/dispatch/drivers", TestContext.Current.CancellationToken);
        return drivers!.Single(driver => driver.Id == driverId).OpenStops;
    }
}
