using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Dispatch.Api.IntegrationTests.Webhooks;

/// <summary>Webhooks this API sends: signed deliveries, retries, the delivery log and URL checks.</summary>
public sealed class OutgoingWebhookTests(ApiFactory api) : IAsyncLifetime
{
    private static readonly string[] _unknownEventTypes = ["parcel.exploded"];

    private HttpClient _admin = null!;

    public async ValueTask InitializeAsync() => _admin = (await TestUsers.SignInNewUserAsync(api, Roles.Admin)).Client;

    public ValueTask DisposeAsync()
    {
        _admin.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_shop_gets_a_signed_delivery_when_it_books_a_parcel()
    {
        using var company = await TestCompany.CreateAsync(api);
        var url = WebhookReceiver.NewUrl();
        var subscription = await SubscribeAsync(company.Shop.Client, url, AppEventTypes.ParcelBooked);

        var parcel = await company.BookAsync();

        // The event went through the outbox and the broker before it reached the webhook dispatcher.
        var delivery = await Eventually.HoldsAsync(
            () => Task.FromResult(api.Subscribers.ReceivedAt(url).FirstOrDefault(webhook => Body(webhook).GetProperty("data").GetProperty("id").GetGuid() == parcel.Id)),
            webhook => webhook is not null);
        var verification = StandardWebhooks.Verify(
            [subscription.Secret],
            delivery!.Headers[StandardWebhooks.IdHeader],
            delivery.Headers[StandardWebhooks.TimestampHeader],
            delivery.Headers[StandardWebhooks.SignatureHeader],
            delivery.Body,
            DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(5));
        Assert.Equal(WebhookVerification.Valid, verification);
        var body = Body(delivery);
        Assert.Equal(AppEventTypes.ParcelBooked, body.GetProperty("type").GetString());
        Assert.Equal(parcel.TrackingCode, body.GetProperty("data").GetProperty("trackingCode").GetString());
        // Webhooks leave the recipient's phone out.
        Assert.False(body.GetProperty("data").TryGetProperty("recipientPhone", out _));
    }

    [Fact]
    public async Task A_shop_never_gets_another_shops_parcel_events()
    {
        using var ours = await TestCompany.CreateAsync(api);
        using var theirs = await TestCompany.CreateAsync(api);
        var ourUrl = WebhookReceiver.NewUrl();
        var theirUrl = WebhookReceiver.NewUrl();
        await SubscribeAsync(ours.Shop.Client, ourUrl, AppEventTypes.ParcelBooked);
        await SubscribeAsync(theirs.Shop.Client, theirUrl, AppEventTypes.ParcelBooked);

        var theirParcel = await theirs.BookAsync();
        var ourParcel = await ours.BookAsync();

        await Eventually.HoldsAsync(() => Task.FromResult(api.Subscribers.ReceivedAt(ourUrl).Count), count => count >= 1);
        await Eventually.HoldsAsync(() => Task.FromResult(api.Subscribers.ReceivedAt(theirUrl).Count), count => count >= 1);
        Assert.All(api.Subscribers.ReceivedAt(ourUrl), webhook => Assert.Equal(ourParcel.Id, Body(webhook).GetProperty("data").GetProperty("id").GetGuid()));
        Assert.All(api.Subscribers.ReceivedAt(theirUrl), webhook => Assert.Equal(theirParcel.Id, Body(webhook).GetProperty("data").GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task Another_users_subscription_is_not_found()
    {
        var owner = await TestUsers.SignInNewUserAsync(api);
        var other = await TestUsers.SignInNewUserAsync(api);
        var subscription = await SubscribeAsync(owner.Client, WebhookReceiver.NewUrl(), AppEventTypes.ParcelDelivered);

        using var read = await other.Client.GetAsync(new Uri($"/v1/webhooks/subscriptions/{subscription.Subscription.Id}", UriKind.Relative), TestContext.Current.CancellationToken);
        using var deleted = await other.Client.DeleteAsync(new Uri($"/v1/webhooks/subscriptions/{subscription.Subscription.Id}", UriKind.Relative), TestContext.Current.CancellationToken);
        var listed = await other.Client.GetFromJsonAsync<List<WebhookSubscriptionResponse>>(new Uri("/v1/webhooks/subscriptions", UriKind.Relative), TestContext.Current.CancellationToken);
        var adminList = await _admin.GetFromJsonAsync<List<WebhookSubscriptionResponse>>(new Uri("/v1/webhooks/subscriptions", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deleted.StatusCode);
        Assert.Empty(listed!);
        Assert.Contains(adminList!, row => row.Id == subscription.Subscription.Id);
        owner.Client.Dispose();
        other.Client.Dispose();
    }

    [Fact]
    public async Task A_failed_delivery_is_retried_with_the_same_webhook_id_and_logged()
    {
        var url = WebhookReceiver.NewUrl();
        api.Subscribers.Answer(url, HttpStatusCode.InternalServerError);
        var subscription = await SubscribeAsync(url, WebhookEndpoints.TestEventType);

        using var queued = await _admin.PostAsync(new Uri($"/v1/webhooks/subscriptions/{subscription.Subscription.Id}/test", UriKind.Relative), null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);

        var log = await Eventually.HoldsAsync(
            () => _admin.GetFromJsonAsync<PagedResult<WebhookDeliveryResponse>>(new Uri($"/v1/webhooks/subscriptions/{subscription.Subscription.Id}/deliveries", UriKind.Relative), TestContext.Current.CancellationToken)!,
            page => page!.Items is [{ Status: "succeeded" }]);
        var entry = log!.Items[0];
        Assert.Equal(2, entry.Attempts);
        Assert.Equal(200, entry.LastStatusCode);
        var received = api.Subscribers.ReceivedAt(url);
        Assert.Equal(2, received.Count);
        Assert.Equal(received[0].Headers[StandardWebhooks.IdHeader], received[1].Headers[StandardWebhooks.IdHeader]);
        Assert.Equal(entry.Id.ToString(), received[0].Headers[StandardWebhooks.IdHeader]);
    }

    [Fact]
    public async Task A_subscriber_that_answers_410_is_turned_off()
    {
        var url = WebhookReceiver.NewUrl();
        api.Subscribers.Answer(url, HttpStatusCode.Gone);
        var subscription = await SubscribeAsync(url, WebhookEndpoints.TestEventType);

        using var queued = await _admin.PostAsync(new Uri($"/v1/webhooks/subscriptions/{subscription.Subscription.Id}/test", UriKind.Relative), null, TestContext.Current.CancellationToken);

        var disabled = await Eventually.HoldsAsync(
            () => _admin.GetFromJsonAsync<WebhookSubscriptionResponse>(new Uri($"/v1/webhooks/subscriptions/{subscription.Subscription.Id}", UriKind.Relative), TestContext.Current.CancellationToken)!,
            current => current is { Enabled: false });
        Assert.Contains("410", disabled!.DisabledReason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://hooks.example.com/plain")]
    [InlineData("https://127.0.0.1/hook")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://10.0.0.8/hook")]
    [InlineData("https://[::1]/hook")]
    [InlineData("https://localhost/hook")]
    [InlineData("https://user:password@hooks.example.com/hook")]
    [InlineData("hooks.example.com/hook")]
    public async Task Urls_that_could_reach_private_networks_or_leak_credentials_are_refused(string url)
    {
        using var response = await _admin.PostAsJsonAsync(
            "/v1/webhooks/subscriptions",
            new { url, eventTypes = new[] { AppEventTypes.ParcelBooked } },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_event_types_are_refused()
    {
        using var response = await _admin.PostAsJsonAsync(
            "/v1/webhooks/subscriptions",
            new { url = WebhookReceiver.NewUrl(), eventTypes = _unknownEventTypes },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Rotating_the_secret_signs_later_deliveries_with_the_new_one()
    {
        var url = WebhookReceiver.NewUrl();
        var subscription = await SubscribeAsync(url, WebhookEndpoints.TestEventType);

        using var rotated = await _admin.PostAsync(new Uri($"/v1/webhooks/subscriptions/{subscription.Subscription.Id}/secret", UriKind.Relative), null, TestContext.Current.CancellationToken);
        var secret = (await rotated.Content.ReadFromJsonAsync<WebhookSecretResponse>(TestContext.Current.CancellationToken))!.Secret;
        Assert.NotEqual(subscription.Secret, secret);
        using var queued = await _admin.PostAsync(new Uri($"/v1/webhooks/subscriptions/{subscription.Subscription.Id}/test", UriKind.Relative), null, TestContext.Current.CancellationToken);

        var delivery = await Eventually.HoldsAsync(() => Task.FromResult(api.Subscribers.ReceivedAt(url) is [var first, ..] ? first : null), webhook => webhook is not null);
        Assert.Equal(
            WebhookVerification.Valid,
            StandardWebhooks.Verify([secret], delivery!.Headers[StandardWebhooks.IdHeader], delivery.Headers[StandardWebhooks.TimestampHeader], delivery.Headers[StandardWebhooks.SignatureHeader], delivery.Body, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5)));
    }

    private Task<WebhookSecretResponse> SubscribeAsync(Uri url, string eventType) => SubscribeAsync(_admin, url, eventType);

    private static async Task<WebhookSecretResponse> SubscribeAsync(HttpClient client, Uri url, string eventType)
    {
        using var response = await client.PostAsJsonAsync(
            "/v1/webhooks/subscriptions",
            new { url, eventTypes = new[] { eventType }, description = "Test" },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<WebhookSecretResponse>(TestContext.Current.CancellationToken))!;
    }

    private static JsonElement Body(ReceivedWebhook webhook) => JsonSerializer.Deserialize<JsonElement>(webhook.Body);
}
