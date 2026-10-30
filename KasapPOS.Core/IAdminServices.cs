namespace KasapPOS.Core;

public interface IAuthService
{
    Task<User?> AuthenticateAsync(string username, string password);
    Task ChangePasswordAsync(int userId, string currentPassword, string newPassword);
    Task ResetPasswordAsync(int userId, string newPassword);
}

public interface IUserService
{
    Task<IEnumerable<User>> GetAllUsersAsync();
    Task<User?> GetUserByIdAsync(int id);
    Task<bool> HasActiveAdminAsync();
    Task<User> CreateInitialAdminAsync(User user, string password);
    Task<User> CreateUserAsync(User user, string password);
    Task<User> UpdateUserAsync(User user);
    Task DeleteUserAsync(int id);
    Task SetActiveAsync(int id, bool isActive);
}

public interface ICategoryService
{
    Task<IEnumerable<Category>> GetAllCategoriesAsync();
    Task<Category> CreateCategoryAsync(string name, string? description = null);
    Task<Category> UpdateCategoryAsync(int id, string name, string? description = null);
    Task DeleteCategoryAsync(int id);
}

public interface IAppSettingsService
{
    Task<string?> GetAsync(string key);
    Task<decimal> GetDecimalAsync(string key, decimal defaultValue);
    Task<bool> GetBoolAsync(string key, bool defaultValue);
    Task SetAsync(string key, string? value);
    Task<Dictionary<string, string?>> GetAllAsync();
}

public interface IStockService
{
    Task<StockEntryResult> ReceiveStockAsync(
        IEnumerable<StockEntryLine> lines,
        string? invoiceNumber,
        string? notes,
        int? userId = null, string? requestId = null);
}

public class StockEntryLine
{
    public string? LotNumber { get; set; }
    public DateTime? ProductionDate { get; set; }
    public DateTime? ExpiresOn { get; set; }
    public int ProductId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public string? Notes { get; set; }
}

public class StockEntryResult
{
    public string ReferenceNumber { get; set; } = string.Empty;
    public decimal TotalCost { get; set; }
    public int LineCount { get; set; }
    public decimal TotalQuantity { get; set; }
}
