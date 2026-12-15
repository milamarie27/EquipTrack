using System.Security.Cryptography;

namespace EquipTrack.Data;

// The one EQUIPTRACK admin account. Its email and password hash come from
// settings (Admin:Email, Admin:PasswordHash), never from the repo:
//   - on this PC: appsettings.Local.json (not in git)
//   - in Docker:  ADMIN_EMAIL / ADMIN_PASSWORD_HASH in the .env file next to compose.yaml
// Make a hash with:  dotnet run -- --hash-password "the password"
// If either setting is missing, admin login is turned off.
public class AdminAccount
{
    private const int Iterations = 210_000;
    private readonly string? _email;
    private readonly string? _hash;

    public AdminAccount(IConfiguration config)
    {
        _email = config["Admin:Email"]?.Trim();
        _hash = config["Admin:PasswordHash"]?.Trim();
    }

    public bool IsConfigured => !string.IsNullOrEmpty(_email) && !string.IsNullOrEmpty(_hash);

    public string Email => _email ?? "";

    public bool IsAdminEmail(string email) =>
        IsConfigured && EmailDirectory.Normalize(email) == EmailDirectory.Normalize(_email!);

    public bool CheckPassword(string password) => IsConfigured && Verify(password, _hash!);

    // Format: v1.<iterations>.<salt base64>.<hash base64> (no '$', so it's safe in .env files)
    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"v1.{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    private static bool Verify(string password, string stored)
    {
        var parts = stored.Split('.');
        if (parts.Length != 4 || parts[0] != "v1" || !int.TryParse(parts[1], out var iterations)) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
