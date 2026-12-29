using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Dispatch.Api.Features.Parcels;

public sealed record ShopResponse(Guid Id, string Name, string Address, PointResponse Location, Guid DepotId);

/// <summary>What a shop does: book parcels, follow them, cancel before pickup. Its store can do the same with an API key.</summary>
internal static class ShopEndpoints
{
    public const string ReadPolicy = "shop.read";
    public const string WritePolicy = "shop.write";

    public static IServiceCollection AddParcels(this IServiceCollection services)
    {
        services.AddOptions<TrackingOptions>().BindConfiguration(TrackingOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<TrackingLinks>();
        services.AddScoped<ParcelService>();
        services.AddScoped<ParcelViews>();
        services.AddScoped<FleetService>();
        services.AddUserOrKeyPolicy(ReadPolicy, ApiKeyScopes.ParcelsRead);
        services.AddUserOrKeyPolicy(WritePolicy, ApiKeyScopes.ParcelsWrite);
        return services;
    }

    public static IEndpointRouteBuilder MapShopEndpoints(this IEndpointRouteBuilder v1)
    {
        var shop = v1.MapGroup("/shop").WithTags("Shop");
        shop.MapGet("/", GetShopAsync).RequireAuthorization(ReadPolicy).WithName("GetShop").WithSummary("Your shop: name, pickup address and depot");
        shop.MapPost("/parcels", BookAsync).RequireAuthorization(WritePolicy).WithIdempotency().WithName("BookParcel")
            .WithSummary("Book a parcel from your shop. A Reference you used before returns that parcel (200) instead of a new one");
        shop.MapGet("/parcels", ListAsync).RequireAuthorization(ReadPolicy).WithName("ListShopParcels").WithSummary("Your parcels, newest first");
        shop.MapGet("/parcels/{id:guid}", GetAsync).RequireAuthorization(ReadPolicy).WithName("GetShopParcel").WithSummary("One of your parcels with its timeline");
        shop.MapPost("/parcels/{id:guid}/cancel", CancelAsync).RequireAuthorization(WritePolicy).WithName("CancelParcel").WithSummary("Cancel a parcel that is not picked up yet");
        return v1;
    }

    private static async Task<Results<Ok<ShopResponse>, ProblemHttpResult>> GetShopAsync(ClaimsPrincipal user, Membership membership, CancellationToken cancellationToken) =>
        await membership.ShopAsync(user, cancellationToken) is { } shop
            ? TypedResults.Ok(new ShopResponse(shop.Id, shop.Name, shop.Address, ParcelViews.Point(shop.Location), shop.DepotId))
            : DispatchProblems.NotMember("shop");

    private static async Task<Results<Created<ParcelResponse>, Ok<ParcelResponse>, ValidationProblem, ProblemHttpResult>> BookAsync(
        BookParcelRequest request,
        ClaimsPrincipal user,
        Membership membership,
        ParcelService parcels,
        ParcelViews views,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (await membership.ShopAsync(user, cancellationToken) is not { } shop)
        {
            return DispatchProblems.NotMember("shop");
        }

        if (!Enum.TryParse<ParcelSize>(request.Size, ignoreCase: true, out _) || int.TryParse(request.Size, out _))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["Size"] = ["Use Small, Medium or Large."] });
        }

        var (parcel, created) = await parcels.BookAsync(shop, request, cancellationToken);
        var response = await views.ToResponseAsync(parcel, cancellationToken);
        return created
            ? TypedResults.Created(ApiVersions.PathFor(http, $"shop/parcels/{parcel.Id}"), response)
            : TypedResults.Ok(response);
    }

    private static async Task<Results<Ok<PagedResult<ParcelResponse>>, ProblemHttpResult>> ListAsync(
        [AsParameters] ParcelListQuery query,
        ClaimsPrincipal user,
        Membership membership,
        ParcelStore store,
        ParcelViews views,
        CancellationToken cancellationToken)
    {
        if (await membership.ShopAsync(user, cancellationToken) is not { } shop)
        {
            return DispatchProblems.NotMember("shop");
        }

        var page = await ParcelStore.ListAsync(store.OfShop(shop.Id), ParcelQueries.Filter(query, null), query.Page ?? 1, query.PageSize ?? Paging.DefaultPageSize, cancellationToken);
        return TypedResults.Ok(new PagedResult<ParcelResponse>(await views.ToResponsesAsync(page.Items, cancellationToken), page.Page, page.PageSize, page.TotalCount));
    }

    private static async Task<Results<Ok<ParcelDetailResponse>, NotFound, ProblemHttpResult>> GetAsync(
        Guid id,
        ClaimsPrincipal user,
        Membership membership,
        ParcelStore store,
        ParcelViews views,
        CancellationToken cancellationToken)
    {
        if (await membership.ShopAsync(user, cancellationToken) is not { } shop)
        {
            return DispatchProblems.NotMember("shop");
        }

        // Another shop's parcel is not found, so ids cannot be probed.
        if (await store.FindAsync(id, cancellationToken) is not { } parcel || parcel.ShopId != shop.Id)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await ParcelQueries.DetailAsync(parcel, store, views, cancellationToken));
    }

    private static async Task<Results<Ok<ParcelResponse>, NotFound, ProblemHttpResult>> CancelAsync(
        Guid id,
        ClaimsPrincipal user,
        Membership membership,
        ParcelService parcels,
        ParcelViews views,
        CancellationToken cancellationToken)
    {
        if (await membership.ShopAsync(user, cancellationToken) is not { } shop)
        {
            return DispatchProblems.NotMember("shop");
        }

        return await ParcelQueries.AnswerAsync(await parcels.CancelAsync(shop, id, cancellationToken), views, cancellationToken);
    }
}

/// <summary>What the parcel endpoints of every role share.</summary>
internal static class ParcelQueries
{
    public static ParcelFilter Filter(ParcelListQuery query, Depot? depot)
    {
        ParcelStatus[]? statuses = null;
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            statuses = [.. query.Status.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(name => Enum.TryParse<ParcelStatus>(name, ignoreCase: true, out var status) ? status : (ParcelStatus?)null)
                .OfType<ParcelStatus>()];
        }

        DateTimeOffset? from = null;
        DateTimeOffset? before = null;
        if (query.Date is { } day)
        {
            // A shop has no depot at hand here; its day is UTC's. Dispatchers get their depot's day.
            (from, before) = depot is null
                ? (new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), new DateTimeOffset(day.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero))
                : DepotClock.DayRange(depot, day);
        }

        return new ParcelFilter(statuses, from, before, query.DriverId);
    }

    public static async Task<ParcelDetailResponse> DetailAsync(Parcel parcel, ParcelStore store, ParcelViews views, CancellationToken cancellationToken) =>
        new(await views.ToResponseAsync(parcel, cancellationToken), [.. (await store.TimelineAsync(parcel.Id, cancellationToken)).Select(ParcelViews.ToResponse)]);

    public static async Task<Results<Ok<ParcelResponse>, NotFound, ProblemHttpResult>> AnswerAsync(ParcelResult result, ParcelViews views, CancellationToken cancellationToken) =>
        result switch
        {
            { Outcome: ParcelOutcome.Done, Parcel: { } parcel } => TypedResults.Ok(await views.ToResponseAsync(parcel, cancellationToken)),
            { Outcome: ParcelOutcome.NotFound } => TypedResults.NotFound(),
            _ => DispatchProblems.For(result.Outcome),
        };
}
