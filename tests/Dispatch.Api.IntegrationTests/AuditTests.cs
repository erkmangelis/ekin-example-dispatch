using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Api.IntegrationTests;

/// <summary>Who changed the company's setup (depots, dispatchers, shops) is kept in the audit history.</summary>
public sealed class AuditTests(ApiFactory api) : IAsyncLifetime
{
    private TestUser _admin = null!;

    public async ValueTask InitializeAsync() => _admin = await TestUsers.SignInNewUserAsync(api, Roles.Admin);

    public ValueTask DisposeAsync()
    {
        _admin.Client.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Opening_a_depot_records_who_did_it_and_its_place_as_text()
    {
        var depot = await CreateDepotAsync();

        await using var scope = api.Services.CreateAsyncScope();
        var entry = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AuditEntries
            .SingleAsync(row => row.EntityType == nameof(Depot) && row.EntityId == depot.ToString(), TestContext.Current.CancellationToken);

        Assert.Equal(AuditAction.Created, entry.Action);
        Assert.Equal(_admin.Id, entry.ActorId);
        Assert.Contains("POINT (4.8566 52.3866)", entry.Changes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task People_are_audited_and_a_drivers_position_is_not()
    {
        var depot = await CreateDepotAsync();
        var dispatcher = await AddMemberAsync(depot, "dispatcher");
        var driver = await AddMemberAsync(depot, "driver");
        var auditor = await TestUsers.SignInNewUserAsync(api, Roles.Auditor);

        var dispatchers = await auditor.Client.GetFromJsonAsync<PagedResult<AdminAuditEntryResponse>>(
            $"/v1/admin/audit?entityType=Dispatcher&entityId={dispatcher}", TestContext.Current.CancellationToken);
        var drivers = await auditor.Client.GetFromJsonAsync<PagedResult<AdminAuditEntryResponse>>(
            $"/v1/admin/audit?entityType=Driver&entityId={driver}", TestContext.Current.CancellationToken);

        Assert.Equal(["Created"], dispatchers!.Items.Select(entry => entry.Action));
        var created = Assert.Single(drivers!.Items);
        Assert.Contains("\"name\"", created.Changes.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("lastPosition", created.Changes.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("lastSeenAt", created.Changes.GetRawText(), StringComparison.OrdinalIgnoreCase);
        auditor.Client.Dispose();
    }

    [Fact]
    public async Task Only_auditors_and_admins_read_the_history()
    {
        var user = await TestUsers.SignInNewUserAsync(api);

        var forbidden = await user.Client.GetAsync("/v1/admin/audit", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        user.Client.Dispose();
    }

    private async Task<Guid> CreateDepotAsync()
    {
        var response = await _admin.Client.PostAsJsonAsync("/v1/admin/depots", new
        {
            name = $"Depot {Guid.NewGuid():N}"[..20],
            address = "Contactweg 40, Amsterdam",
            latitude = 52.3866,
            longitude = 4.8566,
            timeZone = "Europe/Amsterdam",
        }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<DepotResponse>(TestContext.Current.CancellationToken))!.Id;
    }

    private async Task<Guid> AddMemberAsync(Guid depot, string role)
    {
        var response = await _admin.Client.PostAsJsonAsync($"/v1/admin/depots/{depot}/members", new
        {
            role,
            name = "Robin de Wit",
            email = $"{role}-{Guid.NewGuid():N}@example.test",
            vehicle = "Bike",
        }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AddedMember>(TestContext.Current.CancellationToken))!.Id;
    }
}
