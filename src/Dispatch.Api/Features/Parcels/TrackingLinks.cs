using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Dispatch.Api.Features.Parcels;

/// <summary>Tracking link settings, bound from the <c>Tracking</c> section.</summary>
internal sealed class TrackingOptions
{
    public const string SectionName = "Tracking";

    /// <summary>
    /// Signs tracking links. A secret: set it in the environment (Tracking__LinkKey), never in
    /// appsettings. Changing it breaks every tracking link sent so far.
    /// </summary>
    [Required]
    [MinLength(32)]
    public string LinkKey { get; set; } = "";

    /// <summary>Where the tracking page lives, such as https://dispatch.example.com. Links are relative without it.</summary>
    public string? PublicBaseUrl { get; set; }
}

/// <summary>
/// The secret in a tracking link: an HMAC of the parcel's id with <see cref="TrackingOptions.LinkKey"/>.
/// Nothing is stored, so the shop can show the link again at any time, and only someone given the
/// link can open the page: the tracking code alone, printed on the label, is not enough.
/// </summary>
internal sealed class TrackingLinks(IOptions<TrackingOptions> options)
{
    public const int KeyLength = 22;

    public string KeyFor(Guid parcelId)
    {
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Value.LinkKey), parcelId.ToByteArray());
        return Convert.ToBase64String(mac).TrimEnd('=').Replace('+', '-').Replace('/', '_')[..KeyLength];
    }

    /// <summary>Constant-time, so the answer's timing says nothing about how close a guess was.</summary>
    public bool Matches(Guid parcelId, string? key) =>
        key is { Length: KeyLength }
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(KeyFor(parcelId)), Encoding.ASCII.GetBytes(key));

    public string UrlFor(Parcel parcel) =>
        $"{options.Value.PublicBaseUrl?.TrimEnd('/')}/track/{parcel.TrackingCode}?key={KeyFor(parcel.Id)}";
}
