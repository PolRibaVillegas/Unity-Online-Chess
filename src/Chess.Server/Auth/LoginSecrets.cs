using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Chess.Protocol.Auth;

namespace Chess.Server.Auth;

/// <summary>Creates and hashes login codes and session tokens. Only the hashes are stored.</summary>
public sealed class LoginSecrets
{
    private const int TokenBytes = 32;

    // A code has only a million values, so a plain hash would be easy to reverse. This key is never
    // stored: a copy of the database does not reveal codes, and a restart cancels pending ones.
    private readonly byte[] _codeKey = RandomNumberGenerator.GetBytes(32);

    public string NewCode() =>
        RandomNumberGenerator.GetInt32(1_000_000)
            .ToString("D" + AccountRules.CodeLength, CultureInfo.InvariantCulture);

    /// <summary>The email is hashed too, so a hash only matches for the address it was made for.</summary>
    public byte[] HashCode(string normalizedEmail, string code) =>
        HMACSHA256.HashData(_codeKey, Encoding.UTF8.GetBytes(normalizedEmail + "\n" + code));

    public string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

    /// <summary>A token is long and random, so a plain hash is enough.</summary>
    public static byte[] HashToken(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
