using System.Buffers;
using System.Security.Cryptography;

namespace Dispatch.Modules.Parcels;

/// <summary>The tracking code: printed on the label and read aloud, so short and unambiguous. Not a secret.</summary>
internal static class TrackingCodes
{
    // No 0/O, 1/I/L.
    private const string Alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

    private static readonly SearchValues<char> _alphabet = SearchValues.Create(Alphabet);

    public const string Prefix = "DSP-";

    public static string NewCode() => Prefix + RandomNumberGenerator.GetString(Alphabet, Parcel.CodeLength - Prefix.Length);

    /// <summary>Whether <paramref name="code"/> (upper case) could be a tracking code: the prefix, then only the alphabet's characters.</summary>
    public static bool IsWellFormed(string code) =>
        code.Length == Parcel.CodeLength
        && code.StartsWith(Prefix, StringComparison.Ordinal)
        && code.AsSpan(Prefix.Length).IndexOfAnyExcept(_alphabet) < 0;
}
