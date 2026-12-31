using System.Net;
using System.Net.Http.Json;

namespace Dispatch.Api.IntegrationTests;

/// <summary>Admin endpoints check permissions, which come from roles. Everyone else is refused.</summary>
public sealed class PermissionTests(ApiFactory api)
{
    /// <summary>An admin endpoint: only a platform admin may list the depots.</summary>
    private const string AdminList = "/v1/admin/depots";

    [Fact]
    public async Task Signed_out_callers_get_401()
    {
        using var anonymous = api.CreateClient();

        var response = await anonymous.GetAsync(AdminList, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Users_without_the_permission_get_403()
    {
        var member = await TestUsers.SignInNewUserAsync(api);

        var response = await member.Client.GetAsync(AdminList, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        member.Client.Dispose();
    }

    [Fact]
    public async Task An_auditor_cannot_change_the_company()
    {
        var auditor = await TestUsers.SignInNewUserAsync(api, Roles.Auditor);

        var response = await auditor.Client.PostAsJsonAsync("/v1/admin/depots", new { name = "Nope", address = "Nowhere 1", latitude = 52.0, longitude = 4.0, timeZone = "Europe/Amsterdam" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        auditor.Client.Dispose();
    }

    [Fact]
    public async Task An_admin_lists_every_depot()
    {
        using var company = await TestCompany.CreateAsync(api);
        var admin = await TestUsers.SignInNewUserAsync(api, Roles.Admin);

        var depots = await admin.Client.GetFromJsonAsync<List<DepotResponse>>("/v1/admin/depots", TestContext.Current.CancellationToken);

        Assert.Contains(depots!, depot => depot.Id == company.DepotId);
        admin.Client.Dispose();
    }
}
