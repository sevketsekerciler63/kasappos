namespace KasapPOS.Core;

/// <summary>
/// Uygulama genelinde oturum açmış kullanıcıyı taşır. Servis katmanındaki
/// yetki kontrolleri bu bağlamı kullanır. Oturum yoksa (test/komut satırı
/// araçları) servisler sistem işlemi olarak çalışır.
/// </summary>
public static class UserContext
{
    public static User? CurrentUser { get; private set; }

    public static bool IsAuthenticated => CurrentUser != null;

    public static bool IsAdmin => CurrentUser?.Role == UserRole.Admin;

    public static string DisplayName => CurrentUser?.FullName ?? "Sistem";

    public static string Username => CurrentUser?.Username ?? "sistem";

    public static string RoleName => CurrentUser == null
        ? "Sistem"
        : CurrentUser.Role == UserRole.Admin ? "Yönetici" : "Kasiyer";

    public static void SignIn(User user)
    {
        CurrentUser = user;
    }

    public static void SignOut()
    {
        CurrentUser = null;
    }
}
