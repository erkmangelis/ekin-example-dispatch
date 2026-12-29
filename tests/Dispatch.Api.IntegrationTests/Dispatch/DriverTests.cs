using System.Net;
using System.Net.Http.Json;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Health.V1;
using Grpc.Net.Client;
using V1 = Dispatch.Api.Features.Grpc.V1;

namespace Dispatch.Api.IntegrationTests.Dispatch;

/// <summary>A driver's phone: shifts, positions over REST and gRPC, the day's manifest.</summary>
public sealed class DriverTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_position_moves_the_driver_on_the_board()
    {
        using var company = await TestCompany.CreateAsync(api);

        var response = await company.NearDriver.Client.PostAsJsonAsync("/v1/driver/position", new { latitude = 52.3600, longitude = 4.9000, speed = 4.2 }, Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var board = await company.Dispatcher.Client.GetFromJsonAsync<BoardResponse>("/v1/dispatch/board", Token);
        var driver = board!.Drivers.Single(row => row.Id == company.NearDriverId);
        Assert.Equal(new PointResponse(52.36, 4.9), driver.Position);
    }

    [Fact]
    public async Task Off_shift_positions_are_refused_and_the_position_is_hidden()
    {
        using var company = await TestCompany.CreateAsync(api);
        (await company.NearDriver.Client.PostAsJsonAsync("/v1/driver/shift", new { onShift = false }, Token)).EnsureSuccessStatusCode();

        var response = await company.NearDriver.Client.PostAsJsonAsync("/v1/driver/position", new { latitude = 52.36, longitude = 4.90 }, Token);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var drivers = await company.Dispatcher.Client.GetFromJsonAsync<List<DriverResponse>>("/v1/dispatch/drivers", Token);
        Assert.Null(drivers!.Single(row => row.Id == company.NearDriverId).Position);
    }

    [Fact]
    public async Task A_position_from_the_future_is_refused()
    {
        using var company = await TestCompany.CreateAsync(api);

        var response = await company.NearDriver.Client.PostAsJsonAsync("/v1/driver/position", new { latitude = 52.36, longitude = 4.90, recordedAt = DateTimeOffset.UtcNow.AddHours(1) }, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_phone_streams_positions_over_grpc_and_the_last_one_counts()
    {
        using var company = await TestCompany.CreateAsync(api);
        using var channel = OpenChannel();
        var positions = new V1.Positions.PositionsClient(channel);
        var start = DateTimeOffset.UtcNow.AddSeconds(-30);

        using var call = positions.Stream(Bearer(company.NearDriver), cancellationToken: Token);
        for (var step = 0; step < 3; step++)
        {
            await call.RequestStream.WriteAsync(new V1.Position
            {
                Latitude = 52.3700 + (step * 0.001),
                Longitude = 4.8900,
                RecordedAt = Timestamp.FromDateTimeOffset(start.AddSeconds(step * 5)),
            }, Token);
        }

        await call.RequestStream.CompleteAsync();
        var summary = await call;

        Assert.Equal(3, summary.Stored);
        var drivers = await company.Dispatcher.Client.GetFromJsonAsync<List<DriverResponse>>("/v1/dispatch/drivers", Token);
        Assert.Equal(new PointResponse(52.372, 4.89), drivers!.Single(row => row.Id == company.NearDriverId).Position);
    }

    [Fact]
    public async Task Grpc_refuses_someone_who_is_not_a_driver_and_a_driver_off_shift()
    {
        using var company = await TestCompany.CreateAsync(api);
        using var channel = OpenChannel();
        var positions = new V1.Positions.PositionsClient(channel);
        var position = new V1.Position { Latitude = 52.37, Longitude = 4.89 };
        (await company.FarDriver.Client.PostAsJsonAsync("/v1/driver/shift", new { onShift = false }, Token)).EnsureSuccessStatusCode();

        var shop = await Assert.ThrowsAsync<RpcException>(async () => await positions.ReportAsync(position, Bearer(company.Shop), cancellationToken: Token));
        var offShift = await Assert.ThrowsAsync<RpcException>(async () => await positions.ReportAsync(position, Bearer(company.FarDriver), cancellationToken: Token));
        var anonymous = await Assert.ThrowsAsync<RpcException>(async () => await positions.ReportAsync(position, cancellationToken: Token));

        Assert.Equal(StatusCode.PermissionDenied, shop.StatusCode);
        Assert.Equal(StatusCode.FailedPrecondition, offShift.StatusCode);
        Assert.Equal(StatusCode.Unauthenticated, anonymous.StatusCode);
    }

    [Fact]
    public async Task Grpc_health_answers_serving()
    {
        using var channel = OpenChannel();

        var response = await new Health.HealthClient(channel).CheckAsync(new HealthCheckRequest(), cancellationToken: Token);

        Assert.Equal(HealthCheckResponse.Types.ServingStatus.Serving, response.Status);
    }

    [Fact]
    public async Task The_manifest_is_a_pdf_for_the_driver_and_a_csv_for_the_dispatcher()
    {
        using var company = await TestCompany.CreateAsync(api);
        await company.AssignAsync(await company.BookAsync("=HYPERLINK(\"http://evil.example\")"), company.NearDriverId);

        var pdf = await company.NearDriver.Client.GetAsync("/v1/driver/manifest.pdf", Token);
        var csv = await company.Dispatcher.Client.GetAsync($"/v1/dispatch/drivers/{company.NearDriverId}/manifest.csv", Token);

        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", await pdf.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
        var rows = await csv.Content.ReadAsStringAsync(Token);
        Assert.Contains("'=HYPERLINK", rows, StringComparison.Ordinal);
    }

    private static Metadata Bearer(TestUser user) => new() { { "Authorization", $"Bearer {user.AccessToken}" } };

    private GrpcChannel OpenChannel() =>
        GrpcChannel.ForAddress(api.Server.BaseAddress, new GrpcChannelOptions { HttpHandler = api.Server.CreateHandler() });
}
