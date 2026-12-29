using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Dispatch.Api.Demo;

/// <summary>
/// Stands in for the hosted provider in the demo, so visitors need no account: it signs access tokens
/// with a key made at startup and publishes that key the way a provider does. The API validates them
/// through its normal OpenID Connect setup, unchanged. A restart makes a new key and ends every visit.
/// </summary>
internal sealed class DemoIssuer : IDisposable
{
    public const string BasePath = "/demo/oidc";

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly RsaSecurityKey _key;
    private readonly DemoOptions _options;
    private readonly OidcOptions _oidc;
    private readonly TimeProvider _time;

    public DemoIssuer(IOptions<DemoOptions> options, IOptions<OidcOptions> oidc, TimeProvider time)
    {
        _options = options.Value;
        _oidc = oidc.Value;
        _time = time;
        _key = new RsaSecurityKey(_rsa) { KeyId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)) };
    }

    /// <summary>An access token like the provider's: subject, verified email, audience and an end.</summary>
    public string TokenFor(string subject, string email, string name, DateTimeOffset expires)
    {
        var now = _time.GetUtcNow();
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _oidc.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = subject,
                [Membership.EmailClaim] = email,
                [Membership.EmailVerifiedClaim] = true,
                ["name"] = name,
            },
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
        });
    }

    public object Discovery() => new Dictionary<string, object>
    {
        ["issuer"] = _options.Issuer,
        ["jwks_uri"] = $"{_options.Issuer.TrimEnd('/')}/jwks",
        ["id_token_signing_alg_values_supported"] = new[] { SecurityAlgorithms.RsaSha256 },
        ["subject_types_supported"] = new[] { "public" },
        ["response_types_supported"] = new[] { "token" },
    };

    public object KeySet()
    {
        var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(_rsa.ExportParameters(includePrivateParameters: false)) { KeyId = _key.KeyId });
        return new { keys = new[] { new { kty = jwk.Kty, use = "sig", alg = SecurityAlgorithms.RsaSha256, kid = jwk.Kid, n = jwk.N, e = jwk.E } } };
    }

    public void Dispose() => _rsa.Dispose();
}
