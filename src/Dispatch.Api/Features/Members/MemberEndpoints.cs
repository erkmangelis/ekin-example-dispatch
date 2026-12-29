using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Dispatch.Api.Features.Members;

/// <param name="Role">dispatcher, driver or shop.</param>
/// <param name="Id">The dispatcher's, driver's or shop's id.</param>
/// <param name="Name">The dispatcher's, driver's or shop's name.</param>
/// <param name="DepotId">The depot it belongs to.</param>
public sealed record MemberRole(string Role, Guid Id, string Name, Guid DepotId);

/// <param name="UserId">The provider's subject.</param>
/// <param name="Name">The name the provider gave, for the page's header.</param>
/// <param name="Email">The email the provider gave.</param>
/// <param name="Roles">The caller's places in the company. Empty: signed in, but nobody added this email yet.</param>
/// <param name="Permissions">Admin permissions from the provider's roles.</param>
public sealed record CompanyMeResponse(string UserId, string? Name, string? Email, IReadOnlyList<MemberRole> Roles, IReadOnlyList<string> Permissions);

internal static class MemberEndpoints
{
    public static IServiceCollection AddMembers(this IServiceCollection services)
    {
        services.AddScoped<IFleetDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddScoped<IParcelsDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddScoped<FleetStore>();
        services.AddScoped<ParcelStore>();
        services.AddScoped<Membership>();
        return services;
    }

    public static IEndpointRouteBuilder MapMemberEndpoints(this IEndpointRouteBuilder v1)
    {
        v1.MapGet("/me/company", MeAsync).RequireAuthorization().WithTags("Members").WithName("GetMyCompanyRoles")
            .WithSummary("Who you are in the company: dispatcher, driver or shop, and of which depot");
        return v1;
    }

    private static async Task<Ok<CompanyMeResponse>> MeAsync(ClaimsPrincipal user, Membership membership, CancellationToken cancellationToken)
    {
        var member = await membership.OfAsync(user, cancellationToken);
        List<MemberRole> roles = [];
        if (member.Dispatcher is { } dispatcher)
        {
            roles.Add(new MemberRole("dispatcher", dispatcher.Id, dispatcher.Name, dispatcher.DepotId));
        }

        if (member.Driver is { } driver)
        {
            roles.Add(new MemberRole("driver", driver.Id, driver.Name, driver.DepotId));
        }

        if (member.Shop is { } shop)
        {
            roles.Add(new MemberRole("shop", shop.Id, shop.Name, shop.DepotId));
        }

        var permissions = user.FindAll(Permissions.ClaimType).Select(claim => claim.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return TypedResults.Ok(new CompanyMeResponse(user.GetUserId(), Membership.NameOf(user), Membership.EmailOf(user), roles, permissions));
    }
}
