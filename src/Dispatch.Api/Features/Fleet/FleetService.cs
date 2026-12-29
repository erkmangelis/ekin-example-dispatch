using Wolverine.EntityFrameworkCore;

namespace Dispatch.Api.Features.Fleet;

/// <summary>Shift changes, with their integration events in the same transaction. Positions go straight to <see cref="FleetStore"/>.</summary>
internal sealed class FleetService(FleetStore store, IDbContextOutbox<AppDbContext> outbox, TimeProvider time)
{
    /// <summary>Starts or ends the driver's shift. Returns false when it already was in that state.</summary>
    public async Task<bool> SetShiftAsync(Driver driver, bool onShift, bool automatic, CancellationToken cancellationToken)
    {
        var now = RecordMetadata.Now(time);
        await using var transaction = await outbox.DbContext.Database.BeginTransactionAsync(cancellationToken);
        if (!await store.SetShiftAsync(driver, onShift, now, cancellationToken))
        {
            return false;
        }

        if (onShift)
        {
            await outbox.PublishAsync(new DriverShiftStarted(driver.Id, driver.DepotId, now));
        }
        else
        {
            await outbox.PublishAsync(new DriverShiftEnded(driver.Id, driver.DepotId, now, await store.OpenStopsAsync(driver.Id, cancellationToken), automatic));
        }

        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return true;
    }
}
