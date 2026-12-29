using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Api.IntegrationTests;

public sealed class RecordMetadataTests(ApiFactory api)
{
    [Fact]
    public async Task Saves_record_who_booked_a_parcel_and_who_last_changed_it()
    {
        using var company = await TestCompany.CreateAsync(api);
        var parcel = await company.AssignAsync(await company.BookAsync(), company.NearDriverId);

        await using var scope = api.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Parcels
            .AsNoTracking()
            .SingleAsync(row => row.Id == parcel.Id, TestContext.Current.CancellationToken);

        Assert.Equal(company.Shop.Id, stored.CreatedBy);
        Assert.Equal(company.Dispatcher.Id, stored.UpdatedBy);
        Assert.True(stored.UpdatedAt > stored.CreatedAt);
    }
}
