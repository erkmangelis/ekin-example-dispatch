using System.ComponentModel.DataAnnotations;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;

namespace Dispatch.Api.Features.Grpc;

/// <summary>
/// Driver positions over gRPC (<c>fleet.proto</c>). The same rules as <c>POST /v1/driver/position</c>
/// (<see cref="Positions"/>): only a driver on shift, only their own position, never from the future.
/// A stream checks who the caller is once, when it opens, and then each message costs one UPDATE.
/// </summary>
[Authorize]
internal sealed partial class PositionsGrpcService(
    Membership membership,
    FleetStore fleet,
    TimeProvider time,
    ILogger<PositionsGrpcService> logger) : V1.Positions.PositionsBase
{
    public override async Task<V1.StreamSummary> Stream(IAsyncStreamReader<V1.Position> requestStream, ServerCallContext context)
    {
        var driver = await DriverAsync(context);
        var summary = new V1.StreamSummary();
        await foreach (var position in requestStream.ReadAllAsync(context.CancellationToken))
        {
            var result = await StoreAsync(driver, position, context.CancellationToken);
            if (result == PositionResult.OffShift)
            {
                // Ending the shift ends the stream: the phone stops sending.
                throw new RpcException(new Status(StatusCode.FailedPrecondition, "Start your shift first."));
            }

            if (result == PositionResult.Stored)
            {
                summary.Stored++;
            }
            else
            {
                summary.Ignored++;
            }
        }

        LogStreamClosed(logger, driver.Id, summary.Stored, summary.Ignored);
        return summary;
    }

    public override async Task<V1.ReportReply> Report(V1.Position request, ServerCallContext context)
    {
        var driver = await DriverAsync(context);
        var result = await StoreAsync(driver, request, context.CancellationToken);
        return result == PositionResult.OffShift
            ? throw new RpcException(new Status(StatusCode.FailedPrecondition, "Start your shift first."))
            : new V1.ReportReply { Stored = result == PositionResult.Stored };
    }

    private async Task<Driver> DriverAsync(ServerCallContext context) =>
        await membership.DriverAsync(context.GetHttpContext().User, context.CancellationToken)
            ?? throw new RpcException(new Status(StatusCode.PermissionDenied, "Your account is not a driver here yet. Ask the company to add your email."));

    /// <summary>Validates like the REST contract; a bad message is ignored, not fatal to the stream.</summary>
    private async Task<PositionResult> StoreAsync(Driver driver, V1.Position position, CancellationToken cancellationToken)
    {
        var report = new PositionReport
        {
            Latitude = position.Latitude,
            Longitude = position.Longitude,
            Speed = position.HasSpeed ? position.Speed : null,
            RecordedAt = position.RecordedAt?.ToDateTimeOffset(),
        };
        if (!Validator.TryValidateObject(report, new ValidationContext(report), null, validateAllProperties: true)
            || Positions.Check(report, time.GetUtcNow()) is not null)
        {
            return PositionResult.Ignored;
        }

        return await Positions.StoreAsync(fleet, driver, report, time, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Position stream of driver {DriverId} closed: {Stored} stored, {Ignored} ignored")]
    private static partial void LogStreamClosed(ILogger logger, Guid driverId, int stored, int ignored);
}
