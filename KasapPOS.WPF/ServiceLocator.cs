using KasapPOS.Core;
using KasapPOS.Data;
using KasapPOS.Services;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF;

public static class ServiceLocator
{
    public static IUnitOfWork CreateUnitOfWork() => new UnitOfWork(new AppDbContext());

    public static IProductService CreateProductService(IUnitOfWork uow) => new ProductService(uow);

    public static ISaleService CreateSaleService(IUnitOfWork uow) => new SaleService(uow);

    public static ICustomerService CreateCustomerService(IUnitOfWork uow) => new CustomerService(uow);

    public static IAuthService CreateAuthService(IUnitOfWork uow) => new AuthService(uow);

    public static IUserService CreateUserService(IUnitOfWork uow) => new UserService(uow);

    public static ICategoryService CreateCategoryService(IUnitOfWork uow) => new CategoryService(uow);

    public static IAppSettingsService CreateSettingsService(IUnitOfWork uow) => new AppSettingsService(uow);

    public static IStockService CreateStockService(IUnitOfWork uow) => new StockService(uow);

    public static ICarcassService CreateCarcassService(IUnitOfWork uow) => new CarcassService(uow);

    public static IFinanceService CreateFinanceService(IUnitOfWork uow) => new FinanceService(uow);

    public static ISupplierService CreateSupplierService(IUnitOfWork uow) => new SupplierService(uow);

    public static IAuditService CreateAuditService(IUnitOfWork uow) => new AuditService(uow);

    public static ICashRegisterService CreateCashRegisterService(IUnitOfWork uow) => new CashRegisterService(uow);

    public static IReceiptService CreateReceiptService(IUnitOfWork uow) => new ReceiptService(uow);

    public static IBarcodeService BarcodeService { get; } = new BarcodeService();

    public static IBarcodeService CreateBarcodeService(
        string prefix = "2",
        string format = "{PLU:6}{WEIGHT:5}",
        string weightUnit = "g") => new BarcodeService(prefix, format, weightUnit);

    public static async Task RunAsync(Func<IUnitOfWork, Task> action)
    {
        using var uow = CreateUnitOfWork();
        await action(uow);
    }

    public static async Task<T> RunAsync<T>(Func<IUnitOfWork, Task<T>> action)
    {
        using var uow = CreateUnitOfWork();
        return await action(uow);
    }
}

public static class AppSession
{
    public static User? CurrentUser => UserContext.CurrentUser;

    public static bool IsAdmin => UserContext.IsAdmin;
    public static bool IsAuthenticated => UserContext.IsAuthenticated;

    public static void SignIn(User user)
    {
        UserContext.SignIn(user);
    }

    public static void SignOut()
    {
        UserContext.SignOut();
    }
}
