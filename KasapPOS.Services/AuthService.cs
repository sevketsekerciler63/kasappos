using KasapPOS.Core;

namespace KasapPOS.Services;

public class AuthService : IAuthService
{
    private readonly IUnitOfWork _uow;

    public AuthService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public async Task<User?> AuthenticateAsync(string username, string password)
    {
        var normalized = username?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalized) || string.IsNullOrEmpty(password))
        {
            return null;
        }

        var users = await _uow.Users.GetAllAsync();
        var user = users.FirstOrDefault(u =>
            string.Equals(u.Username, normalized, StringComparison.OrdinalIgnoreCase));

        if (user == null || !user.IsActive)
        {
            await new AuditService(_uow).LogForUserAsync(
                normalized.Length > 100 ? normalized[..100] : normalized,
                "Bilinmiyor",
                "Başarısız Giriş",
                "Kullanıcı",
                null,
                "Kullanıcı bulunamadı veya pasif.");
            return null;
        }

        if (!PasswordHasher.VerifyPassword(password, user.PasswordHash))
        {
            await new AuditService(_uow).LogForUserAsync(
                user.Username,
                RoleName(user.Role),
                "Başarısız Giriş",
                "Kullanıcı",
                user.Id,
                "Parola hatalı.");
            return null;
        }

        if (PasswordHasher.NeedsRehash(user.PasswordHash))
        {
            user.PasswordHash = PasswordHasher.HashPassword(password);
        }

        user.LastLoginAt = DateTime.Now;
        await _uow.Users.UpdateAsync(user);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogForUserAsync(
            user.Username,
            RoleName(user.Role),
            "Giriş",
            "Kullanıcı",
            user.Id,
            "Başarılı giriş.");
        return user;
    }

    public async Task ChangePasswordAsync(int userId, string currentPassword, string newPassword)
    {
        if (UserContext.IsAuthenticated &&
            UserContext.CurrentUser!.Id != userId &&
            !UserContext.IsAdmin)
        {
            throw new UnauthorizedAccessException(
                "Başka bir kullanıcının parolasını değiştirme yetkiniz yok.");
        }

        ValidateNewPassword(newPassword);

        var user = await _uow.Users.GetByIdAsync(userId);
        if (user == null)
        {
            throw new KeyNotFoundException("Kullanıcı bulunamadı.");
        }

        if (!PasswordHasher.VerifyPassword(currentPassword, user.PasswordHash))
        {
            throw new InvalidOperationException("Mevcut parola doğru değil.");
        }

        user.PasswordHash = PasswordHasher.HashPassword(newPassword);
        await _uow.Users.UpdateAsync(user);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogAsync(
            "Parola Değiştirme",
            "Kullanıcı",
            user.Id,
            $"{user.Username} | Kullanıcı kendi parolasını değiştirdi.");
    }

    public async Task ResetPasswordAsync(int userId, string newPassword)
    {
        AccessControl.RequireAdmin("Parola sıfırlama");
        ValidateNewPassword(newPassword);

        var user = await _uow.Users.GetByIdAsync(userId);
        if (user == null)
        {
            throw new KeyNotFoundException("Kullanıcı bulunamadı.");
        }

        user.PasswordHash = PasswordHasher.HashPassword(newPassword);
        await _uow.Users.UpdateAsync(user);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogAsync(
            "Parola Sıfırlama",
            "Kullanıcı",
            user.Id,
            $"{user.Username} | Parola yönetici tarafından sıfırlandı.");
    }

    private static string RoleName(UserRole role)
    {
        return role == UserRole.Admin ? "Yönetici" : "Kasiyer";
    }

    private static void ValidateNewPassword(string newPassword)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
        {
            throw new ArgumentException("Yeni parola en az 6 karakter olmalıdır.");
        }
    }
}
