using Microsoft.EntityFrameworkCore;

namespace Dispatch.Api.Data;

/// <summary>Sample data for local development. Never runs outside the Development environment.</summary>
internal sealed partial class DevelopmentSeeder(AppDbContext db, TimeProvider time, ILogger<DevelopmentSeeder> logger)
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (await db.Depots.AnyAsync(cancellationToken))
        {
            return;
        }

        // Accounts live in the provider and link by verified email on first sign-in (see Membership):
        // keycloak/realm.json has dispatcher@, driver@ and shop@example.com with password dev-password.
        var now = time.GetUtcNow();
        await SampleCompany.AddAsync(db, Guid.CreateVersion7(now), SampleCompany.DevelopmentEmails, now, cancellationToken);
        LogSeeded(logger);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Development seed: one depot with its dispatcher, drivers, shops and parcels")]
    private static partial void LogSeeded(ILogger logger);
}
