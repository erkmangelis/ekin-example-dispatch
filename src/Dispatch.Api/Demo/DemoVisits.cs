using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Dispatch.Api.Demo;

/// <summary>One sample account of a visit, with its token.</summary>
/// <param name="Role">dispatcher, driver or shop.</param>
/// <param name="Name">The person's or shop's name in the sample company.</param>
/// <param name="Email">The account's email, made up for this visit.</param>
/// <param name="Token">An access token for the account, signed by the demo issuer.</param>
/// <param name="Bot">True for the drivers the page drives itself, so the board moves.</param>
internal sealed record DemoAccount(string Role, string Name, string Email, string Token, bool Bot);

/// <param name="Id">The visit; its depot has the same id.</param>
/// <param name="ExpiresAt">When the depot and its tokens go.</param>
/// <param name="Accounts">The visitor's dispatcher, driver and shop first, then the bot drivers.</param>
internal sealed record DemoVisit(Guid Id, DateTimeOffset ExpiresAt, IReadOnlyList<DemoAccount> Accounts);

/// <summary>
/// Every visitor gets a depot of their own: the whole sample company, with accounts whose emails exist
/// only in this visit. Nobody sees another visitor's depot (the app's own access rules see to that),
/// and closing the tab and coming back starts from the sample data again.
/// </summary>
internal sealed partial class DemoVisits(IServiceScopeFactory scopes, DemoIssuer issuer, IOptions<DemoOptions> options, TimeProvider time, ILogger<DemoVisits> logger)
{
    /// <summary>Every demo email ends with this, so the demo finds its own accounts and nothing else.</summary>
    public const string EmailDomain = "demo.invalid";

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _visits = new();

    public async Task<DemoVisit?> StartAsync(CancellationToken cancellationToken)
    {
        if (_visits.Count >= options.Value.MaxVisits)
        {
            return null;
        }

        var now = time.GetUtcNow();
        var id = Guid.CreateVersion7(now);
        var expires = now.AddMinutes(options.Value.VisitMinutes);
        string Email(string role, int index) => $"{role}{index + 1}.{id:N}@{EmailDomain}";

        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await SampleCompany.AddAsync(db, id, Email, now, cancellationToken);
            await IndexAsync(scope.ServiceProvider, db, id, cancellationToken);
        }

        _visits[id] = expires;
        LogStarted(logger, id, _visits.Count);

        DemoAccount Account(string role, int index, string name, bool bot = false) =>
            new(role, name, Email(role, index), issuer.TokenFor($"demo-{id:N}-{role}{index + 1}", Email(role, index), name, expires), bot);

        var accounts = new List<DemoAccount>
        {
            Account("dispatcher", 0, SampleCompany.DispatcherName),
            Account("driver", 0, SampleCompany.Drivers[0].Name),
            Account("shop", 0, SampleCompany.Shops[0].Name),
        };
        for (var index = 1; index < SampleCompany.Drivers.Length; index++)
        {
            accounts.Add(Account("driver", index, SampleCompany.Drivers[index].Name, bot: true));
        }

        return new DemoVisit(id, expires, accounts);
    }

    /// <summary>Removes the visits that ran out, or every demo depot on startup (the signing key is new, so their tokens are dead).</summary>
    public async Task SweepAsync(bool all, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var depots = all
            ? await db.Dispatchers.AsNoTracking().Where(member => member.Email.EndsWith("@" + EmailDomain)).Select(member => member.DepotId).Distinct().ToListAsync(cancellationToken)
            : [.. _visits.Where(visit => visit.Value <= now).Select(visit => visit.Key)];
        foreach (var depot in depots)
        {
            await RemoveAsync(scope.ServiceProvider, depot, cancellationToken);
            _visits.TryRemove(depot, out _);
        }

        if (depots.Count > 0)
        {
            LogRemoved(logger, depots.Count, _visits.Count);
        }
    }

    /// <summary>Sample parcels are written straight to the tables, so their search rows are too.</summary>
    private static async Task IndexAsync(IServiceProvider services, AppDbContext db, Guid depotId, CancellationToken cancellationToken)
    {
        var shops = await db.Shops.AsNoTracking().Where(shop => shop.DepotId == depotId).ToDictionaryAsync(shop => shop.Id, shop => shop.Name, cancellationToken);
        var parcels = await db.Parcels.AsNoTracking().Where(parcel => parcel.DepotId == depotId).ToListAsync(cancellationToken);
        var entries = parcels.Select(parcel => SearchIndexer.Entry(ParcelViews.ToWebhookData(parcel, parcel.UpdatedAt), depotId, shops.GetValueOrDefault(parcel.ShopId))).ToList();
        await services.GetRequiredService<SearchProjection>().UpsertAsync(entries, cancellationToken);
    }

    /// <summary>
    /// Deletes a visit's depot and everything in it. Demo only: the app itself never deletes a depot,
    /// and the demo's rows are throwaway sample data, so plain deletes are fine here.
    /// </summary>
    private static async Task RemoveAsync(IServiceProvider services, Guid depotId, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var parcelIds = await db.Parcels.Where(parcel => parcel.DepotId == depotId).Select(parcel => parcel.Id).ToListAsync(cancellationToken);
        var users = $"demo-{depotId:N}-";
        var audited = new List<string> { depotId.ToString() };
        audited.AddRange(await db.Shops.Where(shop => shop.DepotId == depotId).Select(shop => shop.Id.ToString()).ToListAsync(cancellationToken));
        audited.AddRange(await db.Dispatchers.Where(member => member.DepotId == depotId).Select(member => member.Id.ToString()).ToListAsync(cancellationToken));

        await services.GetRequiredService<SearchProjection>().RemoveAsync(parcelIds, cancellationToken);
        await db.Parcels.Where(parcel => parcel.DepotId == depotId).ExecuteDeleteAsync(cancellationToken);
        await db.Shops.Where(shop => shop.DepotId == depotId).ExecuteDeleteAsync(cancellationToken);
        await db.Drivers.Where(driver => driver.DepotId == depotId).ExecuteDeleteAsync(cancellationToken);
        await db.Dispatchers.Where(member => member.DepotId == depotId).ExecuteDeleteAsync(cancellationToken);
        await db.Depots.Where(depot => depot.Id == depotId).ExecuteDeleteAsync(cancellationToken);
        await db.ApiKeys.Where(key => key.OwnerId.StartsWith(users)).ExecuteDeleteAsync(cancellationToken);
        await db.UserProfiles.Where(profile => profile.UserId.StartsWith(users)).ExecuteDeleteAsync(cancellationToken);
        await db.AuditEntries.Where(entry => audited.Contains(entry.EntityId) || (entry.ActorId != null && entry.ActorId.StartsWith(users))).ExecuteDeleteAsync(cancellationToken);

        var notifications = services.GetRequiredService<NotificationsDbContext>();
        await notifications.Notifications.Where(item => item.UserId.StartsWith(users)).ExecuteDeleteAsync(cancellationToken);
        await notifications.Preferences.Where(item => item.UserId.StartsWith(users)).ExecuteDeleteAsync(cancellationToken);
        await notifications.Devices.Where(item => item.UserId.StartsWith(users)).ExecuteDeleteAsync(cancellationToken);
        await notifications.Contacts.Where(item => item.UserId.StartsWith(users)).ExecuteDeleteAsync(cancellationToken);

        var webhooks = services.GetRequiredService<WebhooksDbContext>();
        await webhooks.Subscriptions.Where(item => item.OwnerId != null && item.OwnerId.StartsWith(users)).ExecuteDeleteAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo visit {VisitId} started; {Count} visits alive")]
    private static partial void LogStarted(ILogger logger, Guid visitId, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removed {Removed} demo visits; {Count} still alive")]
    private static partial void LogRemoved(ILogger logger, int removed, int count);
}
