using KasapPOS.Core;

namespace KasapPOS.Services;

public class UserService : IUserService
{
    private readonly IUnitOfWork _uow;

    public UserService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public async Task<IEnumerable<User>> GetAllUsersAsync()
    {
        var users = await _uow.Users.GetAllAsync();
        return users.OrderBy(u => u.FullName).ToList();
    }

    public async Task<User?> GetUserByIdAsync(int id)
    {
        return await _uow.Users.GetByIdAsync(id);
    }

    public async Task<bool> HasActiveAdminAsync()
    {
        var users = await _uow.Users.GetAllAsync();
        return users.Any(u => u.Role == UserRole.Admin && u.IsActive && !u.IsDeleted);
    }

    /// <summary>
    /// Yeni kurulan veritabanında ilk yöneticiyi oluşturur. Bu işlem yalnızca
    /// aktif yönetici yokken çalışır; böylece yetki kontrolü atlanmış bir arka
    /// kapı oluşmaz.
    /// </summary>
    public async Task<User> CreateInitialAdminAsync(User user, string password)
    {
        if (await HasActiveAdminAsync())
        {
            throw new InvalidOperationException("Sistemde aktif bir yönetici zaten var.");
        }

        if (user.Role != UserRole.Admin)
        {
            throw new InvalidOperationException("İlk kullanıcı yönetici rolünde olmalıdır.");
        }

        Validate(user);
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
        {
            throw new ArgumentException("İlk yönetici parolası en az 8 karakter olmalıdır.");
        }

        var users = (await _uow.Users.GetAllAsync()).ToList();
        user.Username = user.Username.Trim();
        user.FullName = user.FullName.Trim();
        if (users.Any(u => string.Equals(u.Username, user.Username, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Bu kullanıcı adı zaten kullanılıyor.");
        }

        user.PasswordHash = PasswordHasher.HashPassword(password);
        user.IsActive = true;
        user.Role = UserRole.Admin;

        var added = await _uow.Users.AddAsync(user);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogForUserAsync(
            added.Username,
            RoleName(added.Role),
            "İlk Yönetici Kurulumu",
            "Kullanıcı",
            added.Id,
            $"{added.Username} | {added.FullName} | İlk yönetici hesabı oluşturuldu.");
        return added;
    }

    public async Task<User> CreateUserAsync(User user, string password)
    {
        AccessControl.RequireAdmin("Kullanıcı ekleme");
        Validate(user);
        if (string.IsNullOrWhiteSpace(password) || password.Length < 6)
        {
            throw new ArgumentException("Parola en az 6 karakter olmalıdır.");
        }

        var users = await _uow.Users.GetAllAsync();
        if (users.Any(u => string.Equals(u.Username, user.Username.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Bu kullanıcı adı zaten kullanılıyor.");
        }

        user.Username = user.Username.Trim();
        user.FullName = user.FullName.Trim();
        user.PasswordHash = PasswordHasher.HashPassword(password);
        user.IsActive = true;

        var added = await _uow.Users.AddAsync(user);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogAsync(
            "Kullanıcı Ekleme",
            "Kullanıcı",
            added.Id,
            $"{added.Username} | {added.FullName} | {RoleName(added.Role)}");
        return added;
    }

    public async Task<User> UpdateUserAsync(User user)
    {
        AccessControl.RequireAdmin("Kullanıcı düzenleme");
        Validate(user);

        var existing = await _uow.Users.GetByIdAsync(user.Id);
        if (existing == null)
        {
            throw new KeyNotFoundException("Kullanıcı bulunamadı.");
        }

        var users = (await _uow.Users.GetAllAsync()).ToList();
        var normalizedUsername = user.Username.Trim();
        if (users.Any(u => u.Id != user.Id &&
                           string.Equals(u.Username, normalizedUsername, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Bu kullanıcı adı zaten kullanılıyor.");
        }

        if (existing.Role == UserRole.Admin && (user.Role != UserRole.Admin || !user.IsActive))
        {
            var otherAdmins = users.Count(u => u.Id != existing.Id && u.Role == UserRole.Admin && u.IsActive);
            if (otherAdmins == 0)
            {
                throw new InvalidOperationException("Son aktif yönetici pasife alınamaz veya rolü değiştirilemez.");
            }
        }

        var previousRole = existing.Role;
        var previousActive = existing.IsActive;

        existing.Username = normalizedUsername;
        existing.FullName = user.FullName.Trim();
        existing.Role = user.Role;
        existing.IsActive = user.IsActive;

        var updated = await _uow.Users.UpdateAsync(existing);
        await _uow.SaveChangesAsync();

        var changes = new List<string> { $"{updated.Username} | {updated.FullName}" };
        if (previousRole != updated.Role)
        {
            changes.Add($"rol {RoleName(previousRole)} → {RoleName(updated.Role)}");
        }

        if (previousActive != updated.IsActive)
        {
            changes.Add(updated.IsActive ? "hesap aktifleştirildi" : "hesap pasife alındı");
        }

        await new AuditService(_uow).LogAsync(
            "Kullanıcı Güncelleme",
            "Kullanıcı",
            updated.Id,
            string.Join(" | ", changes));
        return updated;
    }

    public async Task DeleteUserAsync(int id)
    {
        AccessControl.RequireAdmin("Kullanıcı silme");
        if (UserContext.CurrentUser?.Id == id)
        {
            throw new InvalidOperationException("Kendi hesabınızı silemezsiniz.");
        }

        var existing = await _uow.Users.GetByIdAsync(id);
        if (existing == null)
        {
            throw new KeyNotFoundException("Kullanıcı bulunamadı.");
        }

        if (existing.Role == UserRole.Admin)
        {
            var users = (await _uow.Users.GetAllAsync()).ToList();
            var otherAdmins = users.Count(u => u.Id != id && u.Role == UserRole.Admin && u.IsActive);
            if (otherAdmins == 0)
            {
                throw new InvalidOperationException("Son aktif yönetici silinemez.");
            }
        }

        await _uow.Users.DeleteAsync(id);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogAsync(
            "Kullanıcı Silme",
            "Kullanıcı",
            existing.Id,
            $"{existing.Username} | {existing.FullName} | {RoleName(existing.Role)}");
    }

    public async Task SetActiveAsync(int id, bool isActive)
    {
        AccessControl.RequireAdmin("Kullanıcı durum değiştirme");
        var existing = await _uow.Users.GetByIdAsync(id);
        if (existing == null)
        {
            throw new KeyNotFoundException("Kullanıcı bulunamadı.");
        }

        if (!isActive && existing.Role == UserRole.Admin)
        {
            var users = (await _uow.Users.GetAllAsync()).ToList();
            var otherAdmins = users.Count(u => u.Id != id && u.Role == UserRole.Admin && u.IsActive);
            if (otherAdmins == 0)
            {
                throw new InvalidOperationException("Son aktif yönetici pasife alınamaz.");
            }
        }

        existing.IsActive = isActive;
        await _uow.Users.UpdateAsync(existing);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogAsync(
            isActive ? "Kullanıcı Aktifleştirme" : "Kullanıcı Pasife Alma",
            "Kullanıcı",
            existing.Id,
            $"{existing.Username} | {existing.FullName}");
    }

    private static string RoleName(UserRole role)
    {
        return role == UserRole.Admin ? "Yönetici" : "Kasiyer";
    }

    private static void Validate(User user)
    {
        if (string.IsNullOrWhiteSpace(user.Username))
        {
            throw new ArgumentException("Kullanıcı adı boş olamaz.");
        }

        if (string.IsNullOrWhiteSpace(user.FullName))
        {
            throw new ArgumentException("Ad soyad boş olamaz.");
        }

        if (!Enum.IsDefined(user.Role))
        {
            throw new ArgumentException("Geçersiz kullanıcı rolü.");
        }
    }
}
