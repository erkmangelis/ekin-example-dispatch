using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Api.IntegrationTests.Search;

/// <summary>
/// Search through the HTTP API. Meilisearch gets changes from the sync loop a moment after a parcel's
/// event comes back from the broker, so the tests wait for what they expect (<see cref="SearchAsync"/>).
/// Every test searches for words of its own, because tests share the database.
/// </summary>
public sealed class SearchTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A word no other test uses: letters only, which every tokenizer keeps as one word.</summary>
    internal static string Word() => string.Concat(Guid.NewGuid().ToString("N").Take(12).Select(digit => (char)('a' + Convert.ToInt32(digit.ToString(), 16))));

    [Fact]
    public async Task A_parcel_is_found_by_the_shops_order_reference()
    {
        using var company = await TestCompany.CreateAsync(api);
        var word = Word();
        var parcel = await BookAsync(company, "Anna de Boer", $"Order {word} 1042");

        var page = await SearchAsync(company.Dispatcher.Client, word, hits => hits.Count == 1);

        var hit = Assert.Single(page.Items);
        Assert.Equal(parcel.Id, hit.Id);
        Assert.Contains(parcel.TrackingCode, hit.Title, StringComparison.Ordinal);
        Assert.Contains($"<mark>{word}</mark>", hit.Snippet, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_snippet_escapes_html_in_the_reference()
    {
        using var company = await TestCompany.CreateAsync(api);
        var word = Word();
        await BookAsync(company, "Anna de Boer", $"if a < b && c > d then {word}");

        var hit = Assert.Single((await SearchAsync(company.Dispatcher.Client, word, hits => hits.Count == 1)).Items);

        Assert.Contains("a &lt; b &amp;&amp; c &gt; d", hit.Snippet, StringComparison.Ordinal);
        Assert.Contains($"<mark>{word}</mark>", hit.Snippet, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_query_is_refused()
    {
        using var company = await TestCompany.CreateAsync(api);

        var response = await company.Dispatcher.Client.GetAsync("/v1/dispatch/search?q=", Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Another_depots_parcels_are_never_found()
    {
        using var ours = await TestCompany.CreateAsync(api);
        using var theirs = await TestCompany.CreateAsync(api);
        var word = Word();
        await BookAsync(theirs, "Anna de Boer", word);
        var mine = await BookAsync(ours, "Anna de Boer", word);

        var page = await SearchAsync(ours.Dispatcher.Client, word, hits => hits.Count >= 1);

        Assert.Equal([mine.Id], page.Items.Select(hit => hit.Id));
    }

    [Fact]
    public async Task Only_dispatchers_search()
    {
        using var company = await TestCompany.CreateAsync(api);

        var shop = await company.Shop.Client.GetAsync("/v1/dispatch/search?q=anything", Token);
        var driver = await company.NearDriver.Client.GetAsync("/v1/dispatch/search?q=anything", Token);

        Assert.Equal(HttpStatusCode.Forbidden, shop.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, driver.StatusCode);
    }

    [Fact]
    public async Task A_rebuild_restores_rows_the_search_table_lost()
    {
        using var company = await TestCompany.CreateAsync(api);
        var admin = await TestUsers.SignInNewUserAsync(api, Roles.Admin);
        var word = Word();
        var parcel = await BookAsync(company, "Anna de Boer", word);
        await SearchAsync(company.Dispatcher.Client, word, hits => hits.Count == 1);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            // As if the indexer had failed after the parcel was saved.
            await scope.ServiceProvider.GetRequiredService<SearchDbContext>().Documents.Where(document => document.Id == parcel.Id).ExecuteDeleteAsync(Token);
        }

        var rebuilt = await admin.Client.PostAsync("/v1/admin/search/rebuild", null, Token);

        Assert.Equal(HttpStatusCode.OK, rebuilt.StatusCode);
        Assert.True((await rebuilt.Content.ReadFromJsonAsync<SearchRebuildResult>(Token))!.Indexed >= 1);
        Assert.Equal(parcel.Id, Assert.Single((await SearchAsync(company.Dispatcher.Client, word, hits => hits.Count == 1)).Items).Id);
        admin.Client.Dispose();
    }

    [Fact]
    public async Task Only_admins_rebuild()
    {
        var user = await TestUsers.SignInNewUserAsync(api);

        var response = await user.Client.PostAsync("/v1/admin/search/rebuild", null, Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        user.Client.Dispose();
    }

    /// <summary>Books a parcel whose order reference is <paramref name="reference"/>, which search covers.</summary>
    internal static async Task<ParcelResponse> BookAsync(TestCompany company, string recipient, string? reference)
    {
        var response = await company.Shop.Client.PostAsJsonAsync("/v1/shop/parcels", TestCompany.Booking(recipient, reference), Token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ParcelResponse>(Token))!;
    }

    /// <summary>Searches until the hits satisfy <paramref name="done"/>.</summary>
    internal static Task<PageSlice<ParcelSearchHit>> SearchAsync(HttpClient client, string query, Func<IReadOnlyList<ParcelSearchHit>, bool> done) =>
        Eventually.HoldsAsync(
            async () =>
            {
                var response = await client.GetAsync($"/v1/dispatch/search?q={Uri.EscapeDataString(query)}", Token);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                return (await response.Content.ReadFromJsonAsync<PageSlice<ParcelSearchHit>>(Token))!;
            },
            page => done(page.Items));
}
