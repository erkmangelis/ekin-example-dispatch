using System.Net;
using System.Net.Http.Json;

namespace Dispatch.Api.IntegrationTests.Dispatch;

/// <summary>
/// The provider owns the accounts; the company adds people by email, and an account links itself the
/// first time it signs in with that email, verified by the provider.
/// </summary>
public sealed class MembershipTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_account_with_the_verified_email_becomes_the_driver_the_admin_added()
    {
        var (depot, email) = await AddDriverAsync();
        var account = TestCompany.SignIn(api, email.ToUpperInvariant());

        var me = await account.Client.GetFromJsonAsync<CompanyMeResponse>("/v1/me/company", Token);

        var role = Assert.Single(me!.Roles);
        Assert.Equal(("driver", depot), (role.Role, role.DepotId));
        account.Client.Dispose();
    }

    [Fact]
    public async Task An_unverified_email_links_nothing()
    {
        var (_, email) = await AddDriverAsync();
        var account = TestCompany.SignIn(api, email, verified: false);

        var me = await account.Client.GetFromJsonAsync<CompanyMeResponse>("/v1/me/company", Token);
        var day = await account.Client.GetAsync("/v1/driver", Token);

        Assert.Empty(me!.Roles);
        Assert.Equal(HttpStatusCode.Forbidden, day.StatusCode);
        account.Client.Dispose();
    }

    [Fact]
    public async Task Once_linked_a_second_account_with_the_same_email_gets_nothing()
    {
        var (_, email) = await AddDriverAsync();
        var first = TestCompany.SignIn(api, email);
        var second = TestCompany.SignIn(api, email);

        var firstMe = await first.Client.GetFromJsonAsync<CompanyMeResponse>("/v1/me/company", Token);
        var secondMe = await second.Client.GetFromJsonAsync<CompanyMeResponse>("/v1/me/company", Token);

        Assert.Single(firstMe!.Roles);
        Assert.Empty(secondMe!.Roles);
        first.Client.Dispose();
        second.Client.Dispose();
    }

    [Fact]
    public async Task Adding_the_same_email_twice_answers_409()
    {
        var (depot, email) = await AddDriverAsync();
        var admin = await TestUsers.SignInNewUserAsync(api, Roles.Admin);

        var again = await admin.Client.PostAsJsonAsync($"/v1/admin/depots/{depot}/members", new { role = "driver", name = "Twice", email, vehicle = "Car" }, Token);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        admin.Client.Dispose();
    }

    private async Task<(Guid Depot, string Email)> AddDriverAsync()
    {
        var admin = await TestUsers.SignInNewUserAsync(api, Roles.Admin);
        var created = await admin.Client.PostAsJsonAsync("/v1/admin/depots", new
        {
            name = "Rotterdam",
            address = "Waalhaven 1, Rotterdam",
            latitude = 51.8925,
            longitude = 4.4193,
            timeZone = "Europe/Amsterdam",
        }, Token);
        created.EnsureSuccessStatusCode();
        var depot = (await created.Content.ReadFromJsonAsync<DepotResponse>(Token))!.Id;
        var email = $"driver-{Guid.NewGuid():N}@example.test";
        var added = await admin.Client.PostAsJsonAsync($"/v1/admin/depots/{depot}/members", new { role = "driver", name = "Robin de Wit", email, vehicle = "Van" }, Token);
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        admin.Client.Dispose();
        return (depot, email);
    }
}
