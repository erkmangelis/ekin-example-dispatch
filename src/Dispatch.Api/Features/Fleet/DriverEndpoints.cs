using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Dispatch.Api.Features.Fleet;

public sealed record ShiftRequest
{
    public bool OnShift { get; init; }
}

/// <summary>The driver's side: their day, their shift, their position, and each stop's outcome.</summary>
internal static class DriverEndpoints
{
    public static IEndpointRouteBuilder MapDriverEndpoints(this IEndpointRouteBuilder v1)
    {
        var driver = v1.MapGroup("/driver").WithTags("Driver").RequireAuthorization();
        driver.MapGet("/", DayAsync).WithName("GetDriverDay").WithSummary("You, your depot and your stops: open ones first, then what you closed today");
        driver.MapPost("/shift", ShiftAsync).WithName("SetShift").WithSummary("Start or end your shift. Off shift, nobody sees where you are");
        driver.MapPost("/position", PositionAsync).WithName("ReportPosition")
            .WithSummary("Where you are, one report. Phones with the app stream positions over gRPC instead (fleet.proto)");
        driver.MapPost("/parcels/{id:guid}/pickup", PickUpAsync).WithName("PickUpParcel").WithSummary("You have the parcel: it is out for delivery");
        driver.MapPost("/parcels/{id:guid}/deliver", DeliverAsync).WithName("DeliverParcel").WithSummary("The parcel reached the recipient");
        driver.MapPost("/parcels/{id:guid}/fail", FailAsync).WithName("FailParcel").WithSummary("The parcel could not be delivered; say why");
        driver.MapPost("/trail/erase", EraseTrailAsync).WithName("EraseMyTrail").WithSummary("Forget where you have been: erases your trail in the background");
        driver.MapGet("/manifest.pdf", ManifestPdfAsync).WithName("MyManifestPdf").WithSummary("Your parcels of a day, as a printable PDF");
        return v1;
    }

    private static async Task<Results<Ok<DriverDayResponse>, ProblemHttpResult>> DayAsync(
        ClaimsPrincipal user, Membership membership, FleetStore fleet, ParcelStore parcels, ParcelViews views, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await membership.DriverAsync(user, cancellationToken) is not { } driver || await fleet.FindDepotAsync(driver.DepotId, cancellationToken) is not { } depot)
        {
            return DispatchProblems.NotMember("driver");
        }

        var (today, _) = DepotClock.DayRange(depot, DepotClock.Today(depot, time));
        var stops = await parcels.StopsOfAsync(driver.Id, today, cancellationToken);
        var fresh = await fleet.FindDriverAsync(driver.Id, cancellationToken) ?? driver;
        return TypedResults.Ok(new DriverDayResponse(
            FleetViews.ToResponse(fresh, stops.Count(parcel => ParcelRules.IsOpen(parcel.Status))),
            FleetViews.ToResponse(depot),
            await views.ToResponsesAsync(stops, cancellationToken)));
    }

    private static async Task<Results<Ok<DriverResponse>, ProblemHttpResult>> ShiftAsync(
        ShiftRequest request, ClaimsPrincipal user, Membership membership, FleetService service, FleetStore fleet, CancellationToken cancellationToken)
    {
        if (await membership.DriverAsync(user, cancellationToken) is not { } driver)
        {
            return DispatchProblems.NotMember("driver");
        }

        await service.SetShiftAsync(driver, request.OnShift, automatic: false, cancellationToken);
        var fresh = await fleet.FindDriverAsync(driver.Id, cancellationToken) ?? driver;
        return TypedResults.Ok(FleetViews.ToResponse(fresh, await fleet.OpenStopsAsync(driver.Id, cancellationToken)));
    }

    private static async Task<Results<Accepted<EraseTrailResponse>, ProblemHttpResult>> EraseTrailAsync(
        ClaimsPrincipal user, Membership membership, IJobQueue jobs, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await membership.DriverAsync(user, cancellationToken) is not { } driver)
        {
            return DispatchProblems.NotMember("driver");
        }

        var jobId = await jobs.EnqueueAsync<EraseTrailJob, EraseTrail>(new EraseTrail(driver.Id, time.GetUtcNow()), cancellationToken);
        return TypedResults.Accepted((string?)null, new EraseTrailResponse(jobId));
    }

    private static async Task<Results<Ok<PositionAck>, ValidationProblem, ProblemHttpResult>> PositionAsync(
        PositionReport report, ClaimsPrincipal user, Membership membership, FleetStore fleet, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await membership.DriverAsync(user, cancellationToken) is not { } driver)
        {
            return DispatchProblems.NotMember("driver");
        }

        if (Positions.Check(report, time.GetUtcNow()) is { } error)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["RecordedAt"] = [error] });
        }

        var result = await Positions.StoreAsync(fleet, driver, report, time, cancellationToken);
        return result == PositionResult.OffShift ? DispatchProblems.OffShift() : TypedResults.Ok(new PositionAck(result == PositionResult.Stored, true));
    }

    private static async Task<Results<Ok<ParcelResponse>, NotFound, ProblemHttpResult>> PickUpAsync(
        Guid id, ClaimsPrincipal user, Membership membership, ParcelService service, ParcelViews views, CancellationToken cancellationToken) =>
        await membership.DriverAsync(user, cancellationToken) is { } driver
            ? await ParcelQueries.AnswerAsync(await service.PickUpAsync(driver, id, cancellationToken), views, cancellationToken)
            : DispatchProblems.NotMember("driver");

    private static async Task<Results<Ok<ParcelResponse>, NotFound, ProblemHttpResult>> DeliverAsync(
        Guid id, DeliverParcelRequest request, ClaimsPrincipal user, Membership membership, ParcelService service, ParcelViews views, CancellationToken cancellationToken) =>
        await membership.DriverAsync(user, cancellationToken) is { } driver
            ? await ParcelQueries.AnswerAsync(await service.DeliverAsync(driver, id, request.ReceivedBy, cancellationToken), views, cancellationToken)
            : DispatchProblems.NotMember("driver");

    private static async Task<Results<Ok<ParcelResponse>, NotFound, ProblemHttpResult>> FailAsync(
        Guid id, FailParcelRequest request, ClaimsPrincipal user, Membership membership, ParcelService service, ParcelViews views, CancellationToken cancellationToken) =>
        await membership.DriverAsync(user, cancellationToken) is { } driver
            ? await ParcelQueries.AnswerAsync(await service.FailAsync(driver, id, request.Reason, cancellationToken), views, cancellationToken)
            : DispatchProblems.NotMember("driver");

    private static async Task<IResult> ManifestPdfAsync(
        DateOnly? date, ClaimsPrincipal user, Membership membership, FleetStore fleet, ParcelStore parcels, ParcelViews views, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await membership.DriverAsync(user, cancellationToken) is not { } driver || await fleet.FindDepotAsync(driver.DepotId, cancellationToken) is not { } depot)
        {
            return DispatchProblems.NotMember("driver");
        }

        return await Manifests.PdfAsync(driver, depot, date ?? DepotClock.Today(depot, time), parcels, views, time, cancellationToken);
    }
}

/// <summary>The rules for a position, whichever way it arrives (REST or the gRPC stream).</summary>
internal static class Positions
{
    /// <summary>How far ahead of the server's clock a phone's clock may be.</summary>
    public static readonly TimeSpan MaxClockAhead = TimeSpan.FromMinutes(1);

    /// <summary>How old a report may be: a phone that buffered while offline sends late, but not this late.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    public static string? Check(PositionReport report, DateTimeOffset now) => report.RecordedAt switch
    {
        { } at when at > now + MaxClockAhead => "RecordedAt is in the future; check the phone's clock.",
        { } at when at < now - MaxAge => "RecordedAt is too old to be useful.",
        _ => null,
    };

    public static Task<PositionResult> StoreAsync(FleetStore fleet, Driver driver, PositionReport report, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        // Never later than now: a phone clock running ahead must not lock out the next reports.
        var at = report.RecordedAt is { } recorded && recorded < now ? recorded : now;
        return fleet.ReportPositionAsync(driver.Id, FleetStore.PointAt(report.Latitude, report.Longitude), at, report.Speed, cancellationToken);
    }
}
