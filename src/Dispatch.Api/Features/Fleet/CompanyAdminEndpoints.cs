using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Dispatch.Api.Features.Fleet;

public sealed record CreateDepotRequest
{
    [Required]
    [StringLength(Depot.NameMaxLength, MinimumLength = 1)]
    public string Name { get; init; } = "";

    [Required]
    [StringLength(Depot.AddressMaxLength, MinimumLength = 3)]
    public string Address { get; init; } = "";

    [Range(-90, 90)]
    public double Latitude { get; init; }

    [Range(-180, 180)]
    public double Longitude { get; init; }

    /// <summary>An IANA time zone, such as Europe/Amsterdam.</summary>
    [Required]
    [StringLength(Depot.TimeZoneMaxLength, MinimumLength = 1)]
    public string TimeZone { get; init; } = "";
}

/// <summary>Someone to add to a depot by the email they sign in with.</summary>
public sealed record AddMemberRequest
{
    /// <summary>dispatcher or driver.</summary>
    [Required]
    public string Role { get; init; } = "";

    [Required]
    [StringLength(StaffMember.NameMaxLength, MinimumLength = 1)]
    public string Name { get; init; } = "";

    [Required]
    [EmailAddress]
    [StringLength(StaffMember.EmailMaxLength)]
    public string Email { get; init; } = "";

    [Phone]
    [StringLength(Driver.PhoneMaxLength)]
    public string? Phone { get; init; }

    /// <summary>Drivers only: Bike, Car or Van.</summary>
    public string? Vehicle { get; init; }
}

public sealed record AddShopRequest
{
    [Required]
    [StringLength(Shop.NameMaxLength, MinimumLength = 1)]
    public string Name { get; init; } = "";

    [Required]
    [StringLength(Shop.AddressMaxLength, MinimumLength = 3)]
    public string Address { get; init; } = "";

    [Range(-90, 90)]
    public double Latitude { get; init; }

    [Range(-180, 180)]
    public double Longitude { get; init; }

    /// <summary>The email the shop's account signs in with.</summary>
    [Required]
    [EmailAddress]
    [StringLength(Shop.EmailMaxLength)]
    public string Email { get; init; } = "";
}

public sealed record AddedMember(Guid Id, string Role, string Name, string Email, Guid DepotId);

/// <summary>
/// The company's setup, for admins (<see cref="Permissions.CompanyManage"/>): depots, and who works
/// at or sends from each. People are added by email; their account comes from the identity provider
/// and links itself on their first sign-in (see <see cref="Membership"/>).
/// </summary>
internal static class CompanyAdminEndpoints
{
    public static RouteGroupBuilder MapCompanyAdminEndpoints(this IEndpointRouteBuilder admin)
    {
        var depots = admin.MapGroup("/depots").RequirePermission(Permissions.CompanyManage);
        depots.MapGet("/", ListAsync).WithName("ListDepots").WithSummary("Every depot");
        depots.MapPost("/", CreateAsync).WithName("CreateDepot").WithSummary("Open a depot");
        depots.MapPost("/{id:guid}/members", AddMemberAsync).WithName("AddDepotMember").WithSummary("Add a dispatcher or a driver by email");
        depots.MapPost("/{id:guid}/shops", AddShopAsync).WithName("AddShop").WithSummary("Add a shop the depot serves, with the email it signs in with");
        return depots;
    }

    private static async Task<Ok<List<DepotResponse>>> ListAsync(FleetStore fleet, CancellationToken cancellationToken) =>
        TypedResults.Ok((await fleet.ListDepotsAsync(cancellationToken)).Select(FleetViews.ToResponse).ToList());

    private static async Task<Results<Created<DepotResponse>, ValidationProblem>> CreateAsync(
        CreateDepotRequest request, AppDbContext db, TimeProvider time, HttpContext http, CancellationToken cancellationToken)
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(request.TimeZone, out _))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["TimeZone"] = ["Use an IANA time zone, such as Europe/Amsterdam."] });
        }

        var depot = new Depot
        {
            Id = Guid.CreateVersion7(time.GetUtcNow()),
            Name = request.Name.Trim(),
            Address = request.Address.Trim(),
            Location = FleetStore.PointAt(request.Latitude, request.Longitude),
            TimeZone = request.TimeZone,
        };
        db.Depots.Add(depot);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created(ApiVersions.PathFor(http, $"admin/depots/{depot.Id}"), FleetViews.ToResponse(depot));
    }

    private static async Task<Results<Created<AddedMember>, NotFound, ValidationProblem, Conflict>> AddMemberAsync(
        Guid id, AddMemberRequest request, AppDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!await db.Depots.AnyAsync(depot => depot.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var email = request.Email.Trim().ToLowerInvariant();
        var memberId = Guid.CreateVersion7(time.GetUtcNow());
        switch (request.Role)
        {
            case "dispatcher":
                db.Dispatchers.Add(new Dispatcher { Id = memberId, DepotId = id, Name = request.Name.Trim(), Email = email });
                break;
            case "driver" when Enum.TryParse<Vehicle>(request.Vehicle ?? nameof(Vehicle.Bike), ignoreCase: true, out var vehicle) && !int.TryParse(request.Vehicle, out _):
                db.Drivers.Add(new Driver { Id = memberId, DepotId = id, Name = request.Name.Trim(), Email = email, Phone = request.Phone, Vehicle = vehicle });
                break;
            default:
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["Role"] = ["Use dispatcher, or driver with a Vehicle of Bike, Car or Van."] });
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DatabaseErrors.IsUniqueViolation(exception))
        {
            return TypedResults.Conflict();
        }

        return TypedResults.Created((string?)null, new AddedMember(memberId, request.Role, request.Name.Trim(), email, id));
    }

    private static async Task<Results<Created<AddedMember>, NotFound, Conflict>> AddShopAsync(
        Guid id, AddShopRequest request, AppDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!await db.Depots.AnyAsync(depot => depot.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var shop = new Shop
        {
            Id = Guid.CreateVersion7(time.GetUtcNow()),
            DepotId = id,
            Name = request.Name.Trim(),
            Address = request.Address.Trim(),
            Location = FleetStore.PointAt(request.Latitude, request.Longitude),
            Email = request.Email.Trim().ToLowerInvariant(),
        };
        db.Shops.Add(shop);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DatabaseErrors.IsUniqueViolation(exception))
        {
            return TypedResults.Conflict();
        }

        return TypedResults.Created((string?)null, new AddedMember(shop.Id, "shop", shop.Name, shop.Email, id));
    }
}
