using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Dispatch.Api.IntegrationTests.Dispatch;

/// <summary>
/// The demo: a depot per visitor, signed in through the demo's own issuer, which the API trusts the
/// way it trusts any provider (by fetching its metadata and keys), and gone again when swept.
/// </summary>
public sealed class DemoTests(ApiFactory api)
{
    private const string Issuer = "http://localhost/demo/oidc";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_visitor_gets_a_depot_of_their_own_through_the_demo_issuer()
    {
        await using var demo = Demo();
        using var anonymous = demo.CreateClient();

        var first = await StartAsync(anonymous);
        var second = await StartAsync(anonymous);

        Assert.Equal(["dispatcher", "driver", "shop"], first.Accounts.Where(account => !account.Bot).Select(account => account.Role));
        Assert.Equal(5, first.Accounts.Count(account => account.Bot));
        using var dispatcher = Client(demo, first, "dispatcher");
        var board = await dispatcher.GetFromJsonAsync<BoardResponse>("/v1/dispatch/board", Token);
        Assert.Equal(first.Id, board!.Depot.Id);
        Assert.Equal(7, board.Unassigned.Count);
        Assert.Equal(6, board.Drivers.Count);

        // The second visitor's dispatcher sees none of the first visitor's parcels.
        using var other = Client(demo, second, "dispatcher");
        var read = await other.GetAsync($"/v1/dispatch/parcels/{board.Unassigned[0].Id}", Token);
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);

        using var shop = Client(demo, first, "shop");
        Assert.Equal(HttpStatusCode.OK, (await shop.GetAsync("/v1/shop", Token)).StatusCode);
    }

    [Fact]
    public async Task A_swept_visit_leaves_nothing_behind()
    {
        await using var demo = Demo();
        using var anonymous = demo.CreateClient();
        var visit = await StartAsync(anonymous);

        await demo.Services.GetRequiredService<DemoVisits>().SweepAsync(all: true, Token);

        using var dispatcher = Client(demo, visit, "dispatcher");
        var board = await dispatcher.GetAsync("/v1/dispatch/board", Token);
        Assert.Equal(HttpStatusCode.Forbidden, board.StatusCode);
        await using var scope = demo.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Parcels.AnyAsync(parcel => parcel.DepotId == visit.Id, Token));
        Assert.False(await db.Depots.AnyAsync(depot => depot.Id == visit.Id, Token));
    }

    [Fact]
    public async Task Without_the_demo_there_is_no_issuer_and_no_visits()
    {
        using var client = api.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/v1/demo/visits", null, Token)).StatusCode);
        // Only the web app's fallback page (when it is built) answers there, never a key set.
        var keys = await client.GetAsync("/demo/oidc/jwks", Token);
        Assert.DoesNotContain("\"keys\"", await keys.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
    }

    private WebApplicationFactory<Program> Demo() => api.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("Demo:Enabled", "true");
        builder.UseSetting("Demo:Issuer", Issuer);
        builder.UseSetting("Oidc:Authority", Issuer);
        builder.UseSetting("Oidc:RequireHttpsMetadata", "false");
        builder.ConfigureTestServices(services => services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .PostConfigure<IServer>((options, server) =>
            {
                // Fetch the issuer's metadata from this test server, as the API does over the network.
                var retriever = new HttpDocumentRetriever(new HttpClient(((TestServer)server).CreateHandler())) { RequireHttps = false };
                options.Configuration = null;
                options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                    $"{Issuer}/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(), retriever);
            }));
    });

    private static async Task<DemoVisit> StartAsync(HttpClient client)
    {
        var response = await client.PostAsync("/v1/demo/visits", null, Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DemoVisit>(Token))!;
    }

    private static HttpClient Client(WebApplicationFactory<Program> demo, DemoVisit visit, string role)
    {
        var client = demo.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", visit.Accounts.First(account => account.Role == role).Token);
        return client;
    }
}
