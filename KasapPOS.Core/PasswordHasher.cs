using System.Security.Cryptography;

namespace KasapPOS.Core;

/// <summary>
/// PBKDF2-HMAC-SHA256 tabanlı parola özetleme. Eski SHA-256 kayıtları
/// doğrulama sırasında otomatik olarak yeni biçime yükseltilir.
/// </summary>
public static class PasswordHasher
{
    private const int Iterations = 210_000;
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const string Prefix = "PBKDF2";

    public static string HashPassword(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException("Parola boş olamaz.", nameof(password));
        }

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);

        return $"{Prefix}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public static bool VerifyPassword(string password, string? storedHash)
    {
        if (string.IsNullOrEmpty(storedHash) || string.IsNullOrEmpty(password))
        {
            return false;
        }

        if (storedHash.StartsWith($"{Prefix}$", StringComparison.Ordinal))
        {
            return VerifyPbkdf2(password, storedHash);
        }

        return VerifyLegacySha256(password, storedHash);
    }

    public static bool IsLegacyHash(string? storedHash)
    {
        return !string.IsNullOrEmpty(storedHash) &&
               !storedHash.StartsWith($"{Prefix}$", StringComparison.Ordinal);
    }

    public static bool NeedsRehash(string? storedHash)
    {
        if (string.IsNullOrEmpty(storedHash) || IsLegacyHash(storedHash))
        {
            return true;
        }

        var parts = storedHash.Split('$');
        return parts.Length != 4 ||
               !int.TryParse(parts[1], out var iterations) ||
               iterations < Iterations;
    }

    private static bool VerifyPbkdf2(string password, string storedHash)
    {
        var parts = storedHash.Split('$');
        if (parts.Length != 4 || !int.TryParse(parts[1], out var iterations))
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(
                password,
                salt,
                iterations,
                HashAlgorithmName.SHA256,
                expected.Length);

            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool VerifyLegacySha256(string password, string storedHash)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(password);
        var hash = SHA256.HashData(bytes);
        var actual = Convert.ToBase64String(hash);
        var expectedBytes = System.Text.Encoding.UTF8.GetBytes(storedHash);
        var actualBytes = System.Text.Encoding.UTF8.GetBytes(actual);
        return CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }
}
