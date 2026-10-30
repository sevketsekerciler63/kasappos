namespace KasapPOS.Core;

public interface IProductService
{
    Task<IEnumerable<Product>> GetAllProductsAsync();
    Task<IEnumerable<Category>> GetCategoriesAsync();
    Task<Product?> GetProductByIdAsync(int id);
    Task<Product?> GetProductByBarcodeAsync(string barcode);
    Task<Product> CreateProductAsync(Product product);
    Task<Product> UpdateProductAsync(Product product);
    Task DeleteProductAsync(int id);
    Task<IEnumerable<Product>> GetLowStockProductsAsync();
    Task<bool> UpdateStockAsync(int productId, decimal quantityChange, string movementType, string? notes = null);
    Task<IEnumerable<Product>> SearchProductsAsync(string searchTerm);
}
