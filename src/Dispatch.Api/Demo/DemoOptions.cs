using System.ComponentModel.DataAnnotations;

namespace Dispatch.Api.Demo;

/// <summary>The public demo, bound from the <c>Demo</c> section. Off unless <c>Demo:Enabled</c> is true.</summary>
internal sealed class DemoOptions
{
    public const string SectionName = "Demo";

    public bool Enabled { get; set; }

    /// <summary>
    /// The demo's own token issuer, which must equal <c>Oidc:Authority</c>: the API fetches its keys from
    /// <c>{Issuer}/.well-known/openid-configuration</c> like from any provider, for example
    /// <c>http://localhost:8080/demo/oidc</c> inside the container.
    /// </summary>
    [Required]
    [Url]
    public string Issuer { get; set; } = "";

    /// <summary>How long a visitor's depot lives. Its tokens expire with it; reopening the page starts a fresh one.</summary>
    [Range(5, 24 * 60)]
    public int VisitMinutes { get; set; } = 120;

    /// <summary>Depots alive at once. Past it, new visitors are asked to come back later.</summary>
    [Range(1, 10_000)]
    public int MaxVisits { get; set; } = 200;

    /// <summary>New visits per minute from one address.</summary>
    [Range(1, 1000)]
    public int VisitsPerMinute { get; set; } = 6;
}
