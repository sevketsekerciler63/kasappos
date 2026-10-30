using KasapPOS.Core;

namespace KasapPOS.Services;

public class CategoryService : ICategoryService
{
    private readonly IUnitOfWork _uow;

    public CategoryService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public async Task<IEnumerable<Category>> GetAllCategoriesAsync()
    {
        var categories = await _uow.Categories.GetAllAsync();
        return categories.OrderBy(c => c.Name).ToList();
    }

    public async Task<Category> CreateCategoryAsync(string name, string? description = null)
    {
        AccessControl.RequireAdmin("Kategori ekleme");
        var normalized = NormalizeName(name);
        var categories = await _uow.Categories.GetAllAsync();
        if (categories.Any(c => string.Equals(c.Name, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Bu kategori adı zaten kullanılıyor.");
        }

        var category = new Category
        {
            Name = normalized,
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            IsActive = true
        };

        var added = await _uow.Categories.AddAsync(category);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogAsync(
            "Kategori Ekleme", "Kategori", added.Id, added.Name);
        return added;
    }

    public async Task<Category> UpdateCategoryAsync(int id, string name, string? description = null)
    {
        AccessControl.RequireAdmin("Kategori düzenleme");
        var normalized = NormalizeName(name);
        var existing = await _uow.Categories.GetByIdAsync(id);
        if (existing == null)
        {
            throw new KeyNotFoundException("Kategori bulunamadı.");
        }

        var categories = await _uow.Categories.GetAllAsync();
        if (categories.Any(c => c.Id != id &&
                                string.Equals(c.Name, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Bu kategori adı zaten kullanılıyor.");
        }

        existing.Name = normalized;
        existing.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        var updated = await _uow.Categories.UpdateAsync(existing);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogAsync(
            "Kategori Güncelleme", "Kategori", updated.Id, updated.Name);
        return updated;
    }

    public async Task DeleteCategoryAsync(int id)
    {
        AccessControl.RequireAdmin("Kategori silme");
        var existing = await _uow.Categories.GetByIdAsync(id);
        if (existing == null)
        {
            throw new KeyNotFoundException("Kategori bulunamadı.");
        }

        var products = await _uow.Products.GetAllAsync();
        if (products.Any(p => p.CategoryId == id))
        {
            throw new InvalidOperationException("Bu kategoriye bağlı ürünler olduğu için kategori silinemez.");
        }

        await _uow.Categories.DeleteAsync(id);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogAsync(
            "Kategori Silme", "Kategori", existing.Id, existing.Name);
    }

    private static string NormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Kategori adı boş olamaz.");
        }

        return name.Trim();
    }
}
