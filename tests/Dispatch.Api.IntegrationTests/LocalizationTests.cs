using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Dispatch.Api.IntegrationTests;

public sealed class LocalizationTests(ApiFactory api) : IAsyncLifetime
{
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync() => _client = (await TestUsers.SignInNewUserAsync(api)).Client;

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Validation_errors_are_in_the_language_the_caller_asks_for()
    {
        var response = await PostInvalidBookingAsync("tr-TR,tr;q=0.9,en;q=0.5");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        // tr-TR falls back to tr; the header says which language the body is in.
        Assert.Equal("tr", Assert.Single(response.Content.Headers.ContentLanguage));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("Bir veya daha fazla doğrulama hatası oluştu.", problem.GetProperty("title").GetString());
        Assert.Equal("RecipientName alanı zorunludur.", problem.GetProperty("errors").GetProperty("RecipientName")[0].GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("de-DE")]
    public async Task Callers_without_a_supported_language_get_english(string? acceptLanguage)
    {
        var response = await PostInvalidBookingAsync(acceptLanguage);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("One or more validation errors occurred.", problem.GetProperty("title").GetString());
        Assert.Equal("The RecipientName field is required.", problem.GetProperty("errors").GetProperty("RecipientName")[0].GetString());
    }

    [Fact]
    public async Task Problems_the_framework_writes_are_translated_too()
    {
        using var company = await TestCompany.CreateAsync(api);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/v1/shop/parcels/{Guid.NewGuid()}");
        request.Headers.AcceptLanguage.ParseAdd("tr");

        var response = await company.Shop.Client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("Bulunamadı", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Turkish_callers_still_filter_without_the_turkish_i_rules()
    {
        // Only messages change language. With a Turkish culture, "i" and "I" would not match ignoring case.
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.AssignAsync(await company.BookAsync(), company.NearDriverId);
        (await company.NearDriver.Client.PostAsync($"/v1/driver/parcels/{parcel.Id}/pickup", null, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/shop/parcels?status=pickedup");
        request.Headers.AcceptLanguage.ParseAdd("tr");

        var response = await company.Shop.Client.SendAsync(request, TestContext.Current.CancellationToken);

        var page = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(parcel.Id, Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
    }

    private async Task<HttpResponseMessage> PostInvalidBookingAsync(string? acceptLanguage)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/shop/parcels") { Content = JsonContent.Create(new { recipientName = "", recipientPhone = "+31 6 1234 5678", dropoffAddress = "Spui 12" }) };
        if (acceptLanguage is not null)
        {
            request.Headers.AcceptLanguage.ParseAdd(acceptLanguage);
        }

        return await _client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
