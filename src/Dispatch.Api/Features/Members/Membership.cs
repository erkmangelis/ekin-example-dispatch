using System.Security.Claims;

namespace Dispatch.Api.Features.Members;

/// <summary>Who the caller is in the company: none, one or more of these, each tied to a depot.</summary>
internal sealed record Member(Dispatcher? Dispatcher, Driver? Driver, Shop? Shop)
{
    public static readonly Member Nobody = new(null, null, null);
}

/// <summary>
/// Turns a signed-in account into its places in the company. Accounts live in the identity provider,
/// and the company adds people here by email; the first time an account signs in with that email,
/// verified by the provider, it is linked (see <see cref="FleetStore"/> and <see cref="ParcelStore"/>).
/// After that the provider's <c>sub</c> is what counts, so a changed email changes nothing.
/// </summary>
/// <remarks>Read on every request that needs it, never cached: it decides what the caller may see.</remarks>
internal sealed class Membership(FleetStore fleet, ParcelStore parcels)
{
    public const string EmailClaim = "email";
    public const string EmailVerifiedClaim = "email_verified";

    private Member? _member;

    public async Task<Member> OfAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (_member is not null)
        {
            return _member;
        }

        if (user.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId)
        {
            return Member.Nobody;
        }

        // An API key carries its owner's id and no email: it can only act for an account already linked.
        var email = VerifiedEmail(user);
        _member = new Member(
            await fleet.DispatcherForAsync(userId, email, cancellationToken),
            await fleet.DriverForAsync(userId, email, cancellationToken),
            await parcels.ShopForAsync(userId, email, cancellationToken));
        return _member;
    }

    public async Task<Dispatcher?> DispatcherAsync(ClaimsPrincipal user, CancellationToken cancellationToken) => (await OfAsync(user, cancellationToken)).Dispatcher;

    public async Task<Driver?> DriverAsync(ClaimsPrincipal user, CancellationToken cancellationToken) => (await OfAsync(user, cancellationToken)).Driver;

    public async Task<Shop?> ShopAsync(ClaimsPrincipal user, CancellationToken cancellationToken) => (await OfAsync(user, cancellationToken)).Shop;

    /// <summary>The token's email, only when the provider says it verified it.</summary>
    internal static string? VerifiedEmail(ClaimsPrincipal user) =>
        EmailOf(user) is { Length: > 0 } email
        && string.Equals(user.FindFirstValue(EmailVerifiedClaim), "true", StringComparison.OrdinalIgnoreCase)
            ? email
            : null;

    /// <summary>The token's email claim, under its own name or the one JWT bearer maps it to.</summary>
    internal static string? EmailOf(ClaimsPrincipal user) => user.FindFirstValue(EmailClaim) ?? user.FindFirstValue(ClaimTypes.Email);

    /// <summary>The token's display name, under its own name or the mapped one.</summary>
    internal static string? NameOf(ClaimsPrincipal user) => user.FindFirstValue("name") ?? user.FindFirstValue(ClaimTypes.Name);
}
