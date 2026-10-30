using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class CategoryViewModel : ViewModelBase
{
    public CategoryViewModel()
    {
        AddCommand = new RelayCommand(async _ => await AddAsync());
        UpdateCommand = new RelayCommand(async _ => await UpdateAsync());
        DeleteCommand = new RelayCommand(async _ => await DeleteAsync());
        ClearCommand = new RelayCommand(_ => ClearForm());
        RefreshCommand = new RelayCommand(async _ => await LoadAsync());

        _ = LoadAsync();
    }

    public ObservableCollection<CategoryRow> Categories { get; } = new();

    private CategoryRow? _selectedCategory;
    public CategoryRow? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetProperty(ref _selectedCategory, value))
            {
                OnPropertyChanged(nameof(HasSelectedCategory));
                if (value != null)
                {
                    NameText = value.Name;
                    DescriptionText = value.Description;
                }
            }
        }
    }

    private string _nameText = string.Empty;
    public string NameText
    {
        get => _nameText;
        set => SetProperty(ref _nameText, value);
    }

    private string _descriptionText = string.Empty;
    public string DescriptionText
    {
        get => _descriptionText;
        set => SetProperty(ref _descriptionText, value);
    }

    public bool HasSelectedCategory => SelectedCategory != null;
    public bool HasCategories => Categories.Count > 0;

    public ICommand AddCommand { get; }
    public ICommand UpdateCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand RefreshCommand { get; }

    private async Task LoadAsync(int? selectId = null)
    {
        var (categories, products) = await ServiceLocator.RunAsync(async uow =>
        {
            var categoryService = ServiceLocator.CreateCategoryService(uow);
            var productService = ServiceLocator.CreateProductService(uow);
            var categoryTask = categoryService.GetAllCategoriesAsync();
            var productTask = productService.GetAllProductsAsync();
            await Task.WhenAll(categoryTask, productTask);
            return ((await categoryTask).ToList(), (await productTask).ToList());
        });

        var idToSelect = selectId ?? SelectedCategory?.Id;
        Categories.Clear();
        foreach (var category in categories)
        {
            Categories.Add(new CategoryRow
            {
                Id = category.Id,
                Name = category.Name,
                Description = category.Description ?? string.Empty,
                ProductCount = products.Count(p => p.CategoryId == category.Id)
            });
        }

        SelectedCategory = Categories.FirstOrDefault(c => c.Id == idToSelect);
        OnPropertyChanged(nameof(HasCategories));
    }

    private async Task AddAsync()
    {
        try
        {
            var name = NameText;
            var description = DescriptionText;
            var created = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateCategoryService(uow).CreateCategoryAsync(name, description));

            NotificationService.Show("Kategori eklendi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            ClearForm();
            await LoadAsync(created.Id);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Kategori eklenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task UpdateAsync()
    {
        if (SelectedCategory == null)
        {
            NotificationService.Show("Güncellemek için bir kategori seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var id = SelectedCategory.Id;
            var name = NameText;
            var description = DescriptionText;
            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateCategoryService(uow).UpdateCategoryAsync(id, name, description));

            NotificationService.Show("Kategori güncellendi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadAsync(id);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Kategori güncellenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task DeleteAsync()
    {
        if (SelectedCategory == null)
        {
            NotificationService.Show("Silmek için bir kategori seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (SelectedCategory.ProductCount > 0)
        {
            NotificationService.Show(
                $"Bu kategoriye bağlı {SelectedCategory.ProductCount} ürün bulunuyor. Önce ürünlerin kategorisini değiştirin.",
                "Silinemez",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (!NotificationService.Confirm(
                "Kategoriyi Sil",
                $"'{SelectedCategory.Name}' kategorisini silmek istediğinize emin misiniz?",
                "Kategoriyi Sil",
                "Vazgeç",
                ConfirmTone.Danger))
        {
            return;
        }

        try
        {
            var id = SelectedCategory.Id;
            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateCategoryService(uow).DeleteCategoryAsync(id));

            NotificationService.Show("Kategori silindi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            ClearForm();
            await LoadAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Kategori silinemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ClearForm()
    {
        SelectedCategory = null;
        NameText = string.Empty;
        DescriptionText = string.Empty;
    }
}

public class CategoryRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int ProductCount { get; set; }
    public string ProductCountText => $"{ProductCount} ürün";
}
