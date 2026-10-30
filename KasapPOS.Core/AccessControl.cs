namespace KasapPOS.Core;

/// <summary>
/// Rol bazlı yetki kontrolleri. Oturum açılmamışsa (entegrasyon testleri ve
/// bakım araçları) işlem sistem işlemi sayılır; gerçek kasiyer oturumunda
/// yönetici gerektiren işlemler engellenir.
/// </summary>
public static class AccessControl
{
    public static bool CanManage => !UserContext.IsAuthenticated || UserContext.IsAdmin;

    public static void RequireAdmin(string operation)
    {
        if (UserContext.IsAuthenticated && !UserContext.IsAdmin)
        {
            throw new UnauthorizedAccessException(
                $"{operation} için yönetici yetkisi gerekir. Lütfen yönetici hesabıyla giriş yapın.");
        }
    }

    public static void RequireSignedIn(string operation)
    {
        if (!UserContext.IsAuthenticated)
        {
            throw new UnauthorizedAccessException($"{operation} için oturum açılmalıdır.");
        }
    }
}
