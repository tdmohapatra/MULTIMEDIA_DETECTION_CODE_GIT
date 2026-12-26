using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace STAR.Infrastructure.Security;

public sealed record AuthUserRecord(
    Guid Id,
    string Email,
    string DisplayName,
    string Role,
    string PasswordHash);

public sealed record AuthTokenResult(
    string AccessToken,
    DateTime ExpiresAtUtc,
    string Role,
    string Email,
    string DisplayName);

public sealed record TokenPrincipal(
    Guid UserId,
    string Email,
    string Role,
    DateTime ExpiresAtUtc);

/// <summary>
/// Minimal, dependency-free HMAC-SHA256 JWT + PBKDF2-SHA512 password hashing service.
/// Never hardcodes a secret: loads Security:JwtSigningKey from configuration/env, or
/// generates an ephemeral CSPRNG key per process for local dev.
/// </summary>
public sealed class AuthTokenService
{
    public const string RoleViewer = "Viewer";
    public const string RoleOperator = "Operator";
    public const string RoleResearcher = "Researcher";
    public const string RoleAdmin = "Admin";

    private readonly byte[] _signingKey;
    private readonly int _tokenMinutes;

    public AuthTokenService(string? configuredSecret, int tokenLifetimeMinutes = 60)
    {
        _signingKey = !string.IsNullOrWhiteSpace(configuredSecret) && configuredSecret.Length >= 32
            ? Encoding.UTF8.GetBytes(configuredSecret)
            : RandomNumberGenerator.GetBytes(32);
        _tokenMinutes = Math.Clamp(tokenLifetimeMinutes, 5, 1440);
    }

    public static string HashPassword(string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 210_000, HashAlgorithmName.SHA512, 32);
        return $"pbkdf2-sha512$210000${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool VerifyPassword(string password, string encodedHash)
    {
        if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(encodedHash))
            return false;

        var parts = encodedHash.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha512" || !int.TryParse(parts[1], out var iterations))
            return false;

        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA512, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    public AuthTokenResult IssueToken(AuthUserRecord user)
    {
        var exp = DateTime.UtcNow.AddMinutes(_tokenMinutes);
        var header = Base64Url(Encoding.UTF8.GetBytes("""{"alg":"HS256","typ":"JWT"}"""));
        var payloadObj = new
        {
            sub = user.Id.ToString(),
            email = user.Email,
            name = user.DisplayName,
            role = user.Role,
            exp = new DateTimeOffset(exp).ToUnixTimeSeconds()
        };
        var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(payloadObj));
        var signature = ComputeSignature($"{header}.{payload}");
        return new AuthTokenResult($"{header}.{payload}.{signature}", exp, user.Role, user.Email, user.DisplayName);
    }

    public TokenPrincipal? ValidateToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;

        var parts = token.Split('.');
        if (parts.Length != 3)
            return null;

        var expectedSig = ComputeSignature($"{parts[0]}.{parts[1]}");
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(expectedSig),
                Encoding.ASCII.GetBytes(parts[2])))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(Base64UrlDecode(parts[1]));
            var root = doc.RootElement;
            var expUnix = root.GetProperty("exp").GetInt64();
            var expUtc = DateTimeOffset.FromUnixTimeSeconds(expUnix).UtcDateTime;
            if (expUtc < DateTime.UtcNow)
                return null;

            return new TokenPrincipal(
                Guid.Parse(root.GetProperty("sub").GetString()!),
                root.GetProperty("email").GetString()!,
                root.GetProperty("role").GetString()!,
                expUtc);
        }
        catch
        {
            return null;
        }
    }

    private string ComputeSignature(string signingInput)
    {
        using var hmac = new HMACSHA256(_signingKey);
        return Base64Url(hmac.ComputeHash(Encoding.ASCII.GetBytes(signingInput)));
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded = (padded.Length % 4) switch
        {
            2 => padded + "==",
            3 => padded + "=",
            _ => padded
        };
        return Convert.FromBase64String(padded);
    }
}
