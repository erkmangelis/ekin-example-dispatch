using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Api.IntegrationTests;

/// <summary>Trail points written straight to the database, for job tests.</summary>
internal static class Trails
{
    public static async Task AddAsync(IServiceProvider services, Guid driverId, params DateTimeOffset[] times)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var at in times)
        {
            db.DriverPositions.Add(new DriverPosition { DriverId = driverId, At = at, Location = FleetStore.PointAt(52.38, 4.86) });
        }

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public static async Task<int> CountAsync(IServiceProvider services, Guid driverId)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().DriverPositions
            .CountAsync(position => position.DriverId == driverId, TestContext.Current.CancellationToken);
    }
}
