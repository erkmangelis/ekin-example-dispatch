using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Api.IntegrationTests.Search;

/// <summary>What Meilisearch adds, and the sync loop that feeds it.</summary>
public sealed class MeilisearchTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_typo_in_the_recipients_name_still_finds_the_parcel()
    {
        using var company = await TestCompany.CreateAsync(api);
        var word = SearchTests.Word();
        var parcel = await SearchTests.BookAsync(company, $"Mila {word}", null);
        var typo = word[..4] + (word[4] == 'a' ? 'b' : 'a') + word[5..];

        var page = await SearchTests.SearchAsync(company.Dispatcher.Client, typo, hits => hits.Count == 1);

        Assert.Equal(parcel.Id, page.Items[0].Id);
    }

    [Fact]
    public async Task A_tracking_code_is_found_while_it_is_still_being_typed()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await SearchTests.BookAsync(company, $"Mila {SearchTests.Word()}", null);

        var page = await SearchTests.SearchAsync(company.Dispatcher.Client, parcel.TrackingCode, hits => hits.Any(hit => hit.Id == parcel.Id));

        Assert.Equal(parcel.Id, page.Items[0].Id);
    }

    [Fact]
    public async Task Synced_rows_are_marked_done_and_follow_the_parcels_status()
    {
        using var company = await TestCompany.CreateAsync(api);
        var word = SearchTests.Word();
        var parcel = await SearchTests.BookAsync(company, "Anna de Boer", word);
        await SearchTests.SearchAsync(company.Dispatcher.Client, word, hits => hits.Count == 1);
        await Eventually.HoldsAsync(() => StatusOfAsync(parcel.Id), status => status == "Succeeded");

        (await company.Shop.Client.PostAsync($"/v1/shop/parcels/{parcel.Id}/cancel", null, Token)).EnsureSuccessStatusCode();

        await SearchTests.SearchAsync(company.Dispatcher.Client, $"{word} Cancelled", hits => hits.Count == 1);
    }

    [Fact]
    public async Task A_reindex_swaps_in_an_index_with_every_row()
    {
        using var company = await TestCompany.CreateAsync(api);
        var admin = await TestUsers.SignInNewUserAsync(api, Roles.Admin);
        var word = SearchTests.Word();
        var parcel = await SearchTests.BookAsync(company, "Anna de Boer", word);
        await SearchTests.SearchAsync(company.Dispatcher.Client, word, hits => hits.Count == 1);

        var reindexed = await admin.Client.PostAsync("/v1/admin/search/reindex", null, Token);

        Assert.Equal(HttpStatusCode.OK, reindexed.StatusCode);
        Assert.True(await reindexed.Content.ReadFromJsonAsync<int>(Token) >= 1);
        Assert.Equal(parcel.Id, (await SearchTests.SearchAsync(company.Dispatcher.Client, word, hits => hits.Count == 1)).Items[0].Id);
        var status = await admin.Client.GetFromJsonAsync<SearchStatus>("/v1/admin/search", Token);
        Assert.True(status!.IndexedDocuments >= 1);
        admin.Client.Dispose();
    }

    private async Task<string?> StatusOfAsync(Guid id)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var document = await scope.ServiceProvider.GetRequiredService<SearchDbContext>().Documents.AsNoTracking().FirstOrDefaultAsync(document => document.Id == id, Token);
        return document?.Status.ToString();
    }
}
