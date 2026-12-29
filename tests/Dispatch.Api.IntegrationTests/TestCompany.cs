using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Api.IntegrationTests;

/// <summary>
/// A depot of its own for one test: a dispatcher, two drivers on shift near the depot and a shop,
/// each with an account whose verified email links it on first sign-in, as the provider would.
/// </summary>
internal sealed class TestCompany : IDisposable
{
    public static readonly (double Latitude, double Longitude) DepotPoint = (52.3866, 4.8566);

    // The first driver waits right at the depot, the second about 2 km away.
    public static readonly (double Latitude, double Longitude) NearPoint = (52.3870, 4.8570);
    public static readonly (double Latitude, double Longitude) FarPoint = (52.3700, 4.8800);

    private TestCompany(Guid depotId, Guid shopId, Guid nearDriverId, Guid farDriverId, TestUser dispatcher, TestUser nearDriver, TestUser farDriver, TestUser shop)
    {
        DepotId = depotId;
        ShopId = shopId;
        NearDriverId = nearDriverId;
        FarDriverId = farDriverId;
        Dispatcher = dispatcher;
        NearDriver = nearDriver;
        FarDriver = farDriver;
        Shop = shop;
    }

    public Guid DepotId { get; }

    public Guid ShopId { get; }

    public Guid NearDriverId { get; }

    public Guid FarDriverId { get; }

    public TestUser Dispatcher { get; }

    public TestUser NearDriver { get; }

    public TestUser FarDriver { get; }

    public TestUser Shop { get; }

    public static async Task<TestCompany> CreateAsync(ApiFactory api)
    {
        var tag = Guid.NewGuid().ToString("N")[..10];
        string Email(string role) => $"{role}-{tag}@example.test";

        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var depot = new Depot
        {
            Id = Guid.NewGuid(),
            Name = $"Depot {tag}",
            Address = "Contactweg 40, Amsterdam",
            Location = FleetStore.PointAt(DepotPoint.Latitude, DepotPoint.Longitude),
            TimeZone = "Europe/Amsterdam",
        };
        var dispatcher = new Dispatcher { Id = Guid.NewGuid(), DepotId = depot.Id, Name = "Dana Peters", Email = Email("dispatcher") };
        var near = Driver("Sam Jansen", Email("near"), NearPoint);
        var far = Driver("Noor Bakker", Email("far"), FarPoint);
        var shop = new Shop
        {
            Id = Guid.NewGuid(),
            DepotId = depot.Id,
            Name = $"Shop {tag}",
            Address = "Haarlemmerstraat 52, Amsterdam",
            Location = FleetStore.PointAt(52.3801, 4.8890),
            Email = Email("shop"),
        };
        db.Depots.Add(depot);
        db.Dispatchers.Add(dispatcher);
        db.Drivers.AddRange(near, far);
        db.Shops.Add(shop);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var company = new TestCompany(
            depot.Id,
            shop.Id,
            near.Id,
            far.Id,
            SignIn(api, dispatcher.Email),
            SignIn(api, near.Email),
            SignIn(api, far.Email),
            SignIn(api, shop.Email));

        // The first request links each account to its row, as the first sign-in would.
        foreach (var user in new[] { company.Dispatcher, company.NearDriver, company.FarDriver, company.Shop })
        {
            (await user.Client.GetAsync("/v1/me/company", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        }

        return company;

        Driver Driver(string name, string email, (double Latitude, double Longitude) at) => new()
        {
            Id = Guid.NewGuid(),
            DepotId = depot.Id,
            Name = name,
            Email = email,
            Vehicle = Vehicle.Bike,
            OnShift = true,
            ShiftStartedAt = now.AddHours(-1),
            LastPosition = FleetStore.PointAt(at.Latitude, at.Longitude),
            // A minute ago, so a test's first report is newer and counts.
            LastSeenAt = now.AddMinutes(-1),
        };
    }

    /// <summary>An account at the provider with this verified email, and a client that sends its token.</summary>
    public static TestUser SignIn(ApiFactory api, string email, bool verified = true, params string[] roles)
    {
        var id = Guid.NewGuid().ToString();
        var token = TestTokens.Create(TestTokens.Issuer, TestTokens.Audience, new()
        {
            ["sub"] = id,
            ["email"] = email,
            ["email_verified"] = verified,
            ["roles"] = roles,
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new TestUser(id, token, client);
    }

    /// <summary>Books a parcel from the shop to an address in town.</summary>
    public async Task<ParcelResponse> BookAsync(string recipient = "Anna de Boer", string? reference = null, HttpClient? client = null)
    {
        var response = await (client ?? Shop.Client).PostAsJsonAsync("/v1/shop/parcels", Booking(recipient, reference), TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ParcelResponse>(TestContext.Current.CancellationToken))!;
    }

    public static BookParcelRequest Booking(string recipient = "Anna de Boer", string? reference = null) => new()
    {
        RecipientName = recipient,
        RecipientPhone = "+31 6 5555 0101",
        DropoffAddress = "Prinsengracht 263, Amsterdam",
        DropoffLatitude = 52.3752,
        DropoffLongitude = 4.8840,
        Reference = reference,
    };

    /// <summary>The user's notifications of one type.</summary>
    public static async Task<List<NotificationResponse>> NotificationsAsync(TestUser user, string type)
    {
        var page = await user.Client.GetFromJsonAsync<PagedResult<NotificationResponse>>("/v1/notifications?pageSize=100", TestContext.Current.CancellationToken);
        return [.. page!.Items.Where(notification => notification.Type == type)];
    }

    /// <summary>Assigns the parcel to a driver as the dispatcher and returns it as it is afterwards.</summary>
    public async Task<ParcelResponse> AssignAsync(ParcelResponse parcel, Guid driverId)
    {
        var response = await Dispatcher.Client.PostAsJsonAsync($"/v1/dispatch/parcels/{parcel.Id}/assign", new { driverId, version = parcel.Version }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ParcelResponse>(TestContext.Current.CancellationToken))!;
    }

    public void Dispose()
    {
        Dispatcher.Client.Dispose();
        NearDriver.Client.Dispose();
        FarDriver.Client.Dispose();
        Shop.Client.Dispose();
    }
}
