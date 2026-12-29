using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Api.IntegrationTests;

/// <summary>Booking a parcel takes an Idempotency-Key, so a shop's retry never books twice.</summary>
public sealed class IdempotencyTests(ApiFactory api) : IAsyncLifetime
{
    private TestCompany _company = null!;

    private HttpClient _client = null!;

    public async ValueTask InitializeAsync()
    {
        _company = await TestCompany.CreateAsync(api);
        _client = _company.Shop.Client;
    }

    public ValueTask DisposeAsync()
    {
        _company.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_retry_with_the_same_key_replays_the_first_response_and_creates_nothing()
    {
        var key = Guid.NewGuid().ToString();
        var title = UniqueTitle();

        var first = await PostAsync(key, TestCompany.Booking(title));
        var retry = await PostAsync(key, TestCompany.Booking(title));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal("true", retry.Headers.GetValues(IdempotencyMiddleware.ReplayedHeaderName).Single());
        Assert.False(first.Headers.Contains(IdempotencyMiddleware.ReplayedHeaderName));
        Assert.Equal(first.Headers.Location, retry.Headers.Location);
        Assert.Equal(
            await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await retry.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var page = await _client.GetFromJsonAsync<PagedResult<ParcelResponse>>("/v1/shop/parcels?pageSize=100", TestContext.Current.CancellationToken);
        Assert.Single(page!.Items, parcel => parcel.RecipientName == title);
    }

    [Fact]
    public async Task Reusing_a_key_for_a_different_request_answers_422()
    {
        var key = Guid.NewGuid().ToString();
        await PostAsync(key, TestCompany.Booking(UniqueTitle()));

        var response = await PostAsync(key, TestCompany.Booking(UniqueTitle()));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task A_retry_while_the_first_request_runs_answers_409()
    {
        var key = Guid.NewGuid().ToString();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var now = DateTimeOffset.UtcNow;
            await scope.ServiceProvider.GetRequiredService<IIdempotencyStore>().TryReserveAsync(
                new IdempotencyRecord { Scope = await ScopeAsync(), Key = key, RequestHash = "running", CreatedAt = now, ExpiresAt = now.AddHours(1) },
                TestContext.Current.CancellationToken);
        }

        var response = await PostAsync(key, TestCompany.Booking(UniqueTitle()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("too-long")]
    public async Task An_invalid_key_answers_400(string key)
    {
        if (key == "too-long")
        {
            key = new string('k', IdempotencyRecord.KeyMaxLength + 1);
        }

        var response = await PostAsync(key, TestCompany.Booking(UniqueTitle()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Keys_belong_to_the_caller_who_sent_them()
    {
        var key = Guid.NewGuid().ToString();
        using var otherCompany = await TestCompany.CreateAsync(api);
        var other = otherCompany.Shop;
        await PostAsync(key, TestCompany.Booking(UniqueTitle()));

        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/shop/parcels") { Content = JsonContent.Create(TestCompany.Booking(UniqueTitle())) };
        request.Headers.Add(IdempotencyMiddleware.HeaderName, key);
        var response = await other.Client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(response.Headers.Contains(IdempotencyMiddleware.ReplayedHeaderName));
    }

    private Task<string> ScopeAsync() => Task.FromResult(_company.Shop.Id);

    private async Task<HttpResponseMessage> PostAsync(string key, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/shop/parcels") { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation(IdempotencyMiddleware.HeaderName, key);
        return await _client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string UniqueTitle() => $"Recipient {Guid.NewGuid():N}"[..40];
}
