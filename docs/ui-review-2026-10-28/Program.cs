using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Xml.Linq;
using KasapPOS.Core;
using KasapPOS.Data;
using KasapPOS.Services;
using KasapPOS.WPF.ViewModels;
using KasapPOS.WPF.Views;

public static class UiReview
{
    private static string _output = null!;
    private static int _failures;

    [STAThread]
    public static int Main(string[] args)
    {
        _output = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(_output);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", Path.Combine(_output, $"preview-{Guid.NewGuid():N}.db"));
        using (var db = new AppDbContext())
        {
            DatabaseInitializer.InitializeAsync(db).GetAwaiter().GetResult();
            var category = new Category { Name = "Dana" };
            db.Categories.Add(category);
            foreach (var (name, price, stock) in new[] { ("Dana kıyma", 680m, 24.750m), ("Dana kuşbaşı", 820m, 18.250m),
                         ("Dana antrikot", 1250m, 8.500m), ("Dana bonfile", 1450m, 0m), ("Izgara köfte", 720m, 12m) })
                db.Products.Add(new Product { Name = name, Category = category, SalesPrice = price,
                    StockQuantity = stock, Unit = ProductUnit.Kilogram, IsActive = true, ProductCode = name, Barcode = Guid.NewGuid().ToString("N") });
            db.CashRegisterSessions.Add(new CashRegisterSession { OpenedBy = "Önizleme", OpeningBalance = 1500m });
            db.Customers.Add(new Customer { Name = "Örnek Restoran ve Gıda İşletmesi", Phone = "05320000000", Email = "ornek@example.invalid" });
            db.SaveChanges();
            using var uow = new UnitOfWork(db);
            var raw = new ProductService(uow).CreateProductAsync(new Product
                { Name = "Ham dana karkas", CategoryId = category.Id, Unit = ProductUnit.Kilogram,
                  SalesPrice = 600m, Barcode = "1234567890135", ProductCode = "raw-preview" }).GetAwaiter().GetResult();
            var supplier = new SupplierService(uow).CreateSupplierAsync(new Supplier { Name = "Örnek Et Tedarik İşletmesi" }).GetAwaiter().GetResult();
            new SupplierService(uow).CreatePurchaseInvoiceAsync(new PurchaseInvoice
                { SupplierId = supplier.Id, InvoiceNumber = "AF-2026-001", InvoiceDate = DateTime.Today },
                new[] { new PurchaseInvoiceLineInput { ProductId = raw.Id, Quantity = 20m, UnitCost = 300m, LotNumber = "HAM-2026-001", ExpiresOn = DateTime.Today.AddDays(2) } }).GetAwaiter().GetResult();
            var sample = db.Products.First(p => p.Name == "Dana kıyma");
            sample.PLUCode = "12"; db.Products.First(p => p.Name == "Dana antrikot").PLUCode = "13"; db.SaveChanges();
            new StockService(uow).ReceiveStockAsync(new[]
            {
                new StockEntryLine { ProductId = sample.Id, Quantity = 2, UnitCost = 300, LotNumber = "STT-GECMIS", ExpiresOn = DateTime.Today.AddDays(-1) },
                new StockEntryLine { ProductId = sample.Id, Quantity = 3, UnitCost = 300, LotNumber = "STT-YAKIN", ExpiresOn = DateTime.Today.AddDays(1) }
            }, "Parti önizleme", null).GetAwaiter().GetResult();
            var lotSale = new SaleService(uow).CreateSaleAsync(new Sale { PaymentMethod = PaymentMethod.Kart,
                Items = new List<SaleItem> { new() { ProductId = sample.Id, Quantity = 1, UnitPrice = 680 } } }).GetAwaiter().GetResult();
            new SaleService(uow).RefundSaleAsync(lotSale.Id).GetAwaiter().GetResult();
        }
        var user = new User { Username = "preview", FullName = "Örnek Yönetici", Role = UserRole.Admin };
        UserContext.SignIn(user);
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(KasapPOS.WPF.App).TypeHandle);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var sourceText = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "KasapPOS.WPF", "App.xaml"));
        sourceText = System.Text.RegularExpressions.Regex.Replace(sourceText, "clr-namespace:([^\";]+)", "$0;assembly=KasapPOS.WPF");
        var source = XDocument.Parse(sourceText);
        var resources = source.Root!.Elements().Single().Elements().Single();
        foreach (var attribute in source.Root.Attributes().Where(a => a.IsNamespaceDeclaration))
            resources.SetAttributeValue(attribute.Name, attribute.Value);
        app.Resources = (ResourceDictionary)XamlReader.Parse(resources.ToString());
        foreach (var (width, height) in new[] { (810, 460), (810, 600), (1170, 680) })
        {
            foreach (var method in Enum.GetValues<PaymentMethod>())
            {
                var vm = Fresh(() => new SaleViewModel());
                Pump();
                vm.SelectedProduct = vm.Products.First(p => p.Name == "Dana kıyma");
                vm.QuantityText = "1,250";
                vm.AddSelectedProductCommand.Execute(null);
                Pump();
                vm.SelectedPaymentMethod = method;
                vm.CashReceivedText = "1000";
                Render($"sale-{method}-{width}x{height}", new SaleView { DataContext = vm }, width, height);
            }
        }
        var empty = Fresh(() => new SaleViewModel()); Pump(); empty.SearchText = "bulunmayan ürün";
        Render("sale-empty", new SaleView { DataContext = empty }, 810, 600);
        foreach (var (name, view) in new (string, FrameworkElement)[] {
            ("products", new ProductView { DataContext = Fresh(() => new ProductListViewModel()) }),
            ("customers", new CustomerView { DataContext = Fresh(() => new CustomerListViewModel()) }),
            ("cash", new CashRegisterView { DataContext = Fresh(() => new CashRegisterViewModel()) }),
            ("reports", new DashboardView { DataContext = Fresh(() => new DashboardViewModel()) }) })
        {
            Pump(); Render(name, view, 810, 600);
        }
        var main = new MainWindow(); Pump();
        Render("shell", (FrameworkElement)main.Content, 1360, 740);
        if (main.DataContext is MainViewModel { CurrentView: SaleViewModel shellSale })
        {
            shellSale.SelectedProduct = shellSale.Products.First(p => p.Name == "Dana kıyma");
            shellSale.QuantityText = "1,250";
            shellSale.AddSelectedProductCommand.Execute(null); Pump();
            shellSale.CashReceivedText = "1000";
            Render("shell-populated", (FrameworkElement)main.Content, 1360, 740);
        }
        var recovery = Fresh(() => new SaleViewModel()); Pump();
        recovery.SelectedProduct = recovery.Products.First(p => p.Name == "Dana kıyma");
        recovery.AddSelectedProductCommand.Execute(null); Pump();
        var restoredSale = new SaleViewModel(); Pump();
        if (main.DataContext is MainViewModel shell)
        {
            shell.CurrentView = restoredSale;
            foreach (var size in new[] { (1080, 520), (1360, 740) })
                Render($"shell-restored-{size.Item1}", (FrameworkElement)main.Content, size.Item1, size.Item2);
            var broken = Fresh(() => { var store = new KasapPOS.WPF.Services.FormDraftStore(); store.Save("sale", 0, Guid.NewGuid().ToString("N"), "{bozuk", null, null); return new SaleViewModel(); }); Pump();
            shell.CurrentView = broken;
            foreach (var size in new[] { (1080, 520), (1360, 740) })
                Render($"shell-draft-error-{size.Item1}", (FrameworkElement)main.Content, size.Item1, size.Item2);
            if (broken.CanUseDraft) { _failures++; Console.WriteLine("FAIL | corrupt draft form is enabled"); }
        }
        var login = new LoginWindow();
        Render("login", (FrameworkElement)login.Content, 980, 560);
        foreach (var tone in Enum.GetValues<KasapPOS.WPF.Services.ConfirmTone>())
        {
            var confirm = new ConfirmWindow("İşlemi onaylayın", "Bu bir deneme ekranıdır. Seçili kayıtta değişiklik yapmadan önce bilgileri kontrol edin.", "Onayla", "Vazgeç", tone);
            Render($"confirm-{tone}", (FrameworkElement)confirm.Content, 522, 300);
        }
        foreach (var width in new[] { 810, 1170 })
        foreach (var (name, create) in new (string, Func<FrameworkElement>)[] {
            ("lots", () => new StockLotView { DataContext = Fresh(() => new StockLotViewModel()) }),
            ("stock-entry", () => new StockEntryView { DataContext = Fresh(() => new StockEntryViewModel()) }),
            ("carcass", () => new CarcassView { DataContext = Fresh(() => new CarcassViewModel()) }),
            ("purchases", () => new PurchaseInvoiceView { DataContext = Fresh(() => new PurchaseInvoiceViewModel()) }),
            ("sale-history", () => new SaleHistoryView { DataContext = Fresh(() => new SaleHistoryViewModel()) }),
            ("suppliers", () => new SupplierView { DataContext = Fresh(() => new SupplierListViewModel()) }),
            ("users", () => new UserManagementView { DataContext = Fresh(() => new UserManagementViewModel()) }),
            ("backup", () => new BackupView { DataContext = Fresh(() => new BackupViewModel()) }),
            ("audit", () => new AuditLogView { DataContext = Fresh(() => new AuditLogViewModel()) }) })
        { var view = create(); Pump(); Render($"{name}-{width}", view, width, 680); }
        var lotsVm = Fresh(() => new StockLotViewModel()); Pump();
        foreach (var (name, select) in new (string, Func<StockLotRow, bool>)[] {
            ("held", row => row.IsOnHold), ("expired", row => row.IsExpired),
            ("unknown", row => !row.ExpiresOn.HasValue && row.RemainingQuantity > 0) })
        {
            lotsVm.SelectedLot = lotsVm.Lots.First(select); Pump();
            Render($"lots-{name}", new StockLotView { DataContext = lotsVm }, 810, 680);
        }
        lotsVm.SelectedLot = lotsVm.Lots.First(row => row.IsOnHold);
        var lotActions = new StockLotView { DataContext = lotsVm };
        ExpandAll(lotActions);
        lotsVm.ReasonText = "Ürün / etiket kontrolü"; lotsVm.DisposalQuantityText = "0,5";
        var actionScroller = (ScrollViewer)lotActions.FindName("ActionScroller");
        actionScroller.ScrollToVerticalOffset(120); Pump();
        Render("lots-actions", lotActions, 810, 680);
        actionScroller.ScrollToEnd(); Pump();
        Render("lots-actions-bottom", lotActions, 810, 680);
        var purchaseDates = new PurchaseInvoiceView { DataContext = Fresh(() => new PurchaseInvoiceViewModel()) }; Pump();
        ExpandAll(purchaseDates);
        Render("purchase-lot-dates", purchaseDates, 810, 680);
        using (var labelDb = new AppDbContext())
        {
            foreach (var (name, productName) in new[] { ("label-known-lot", "Dana kıyma"), ("label-unknown-lot", "Dana antrikot") })
            {
                var product = labelDb.Products.First(p => p.Name == productName);
                var lots = labelDb.StockLots.Where(l => l.ProductId == product.Id).ToList();
                var label = new LabelPrintWindow(product, new Dictionary<string, string?>(), lots);
                Render(name, (FrameworkElement)label.Content, 1060, 760);
            }
        }
        var linkedVm = Fresh(() => new CarcassViewModel()); Pump();
        linkedVm.SelectedSource = linkedVm.Sources.Single(); linkedVm.GrossWeightText = "8"; linkedVm.Cuts.Single().WeightText = "6,4";
        foreach (var width in new[] { 810, 1170 }) Render($"carcass-linked-{width}", new CarcassView { DataContext = linkedVm }, width, 680);
        var carcassDates = new CarcassView { DataContext = linkedVm }; Pump();
        ExpandAll(carcassDates);
        Render("carcass-lot-dates", carcassDates, 810, 680);
        var directVm = Fresh(() => new CarcassViewModel()); Pump(); directVm.UseInvoiceSource = false;
        directVm.SupplierNameText = "Faturasız örnek giriş"; directVm.GrossWeightText = "8"; directVm.PurchasePricePerKgText = "300";
        foreach (var width in new[] { 810, 1170 }) Render($"carcass-direct-{width}", new CarcassView { DataContext = directVm }, width, 680);
        using (var db = new AppDbContext())
        using (var uow = new UnitOfWork(db))
        {
            new CarcassService(uow).CreateBatchAsync(new CarcassBatch
                { PurchaseInvoiceItemId = linkedVm.SelectedSource.PurchaseInvoiceItemId, CarcassType = "Dana Karkas", GrossWeight = 8, EntryDate = DateTime.Today },
                new[] { new CarcassCutInput { ProductId = linkedVm.Cuts.Single().ProductId, Weight = 6.4m } }).GetAwaiter().GetResult();
        }
        var historyVm = Fresh(() => new CarcassViewModel()); Pump(); historyVm.SelectedBatch = historyVm.Batches.Single();
        foreach (var width in new[] { 810, 1170 }) Render($"carcass-linked-history-{width}", new CarcassView { DataContext = historyVm }, width, 680);
        var customerVm = Fresh(() => new CustomerListViewModel()); Pump(); customerVm.SelectedCustomer = customerVm.Customers.First(); Pump();
        Render("customer-detail", new CustomerView { DataContext = customerVm }, 810, 600);
        customerVm.SelectedCustomer = new CustomerListItem { Id = 1, Name = "Uzun Ünvanlı Restoran ve Gıda İşletmesi", TotalDebt = 1250m };
        Pump(); Render("customer-debt", new CustomerView { DataContext = customerVm }, 810, 680);
        customerVm.SelectedCustomer = new CustomerListItem { Id = 1, Name = "Uzun Ünvanlı Restoran ve Gıda İşletmesi", TotalDebt = -250m };
        Pump(); Render("customer-credit", new CustomerView { DataContext = customerVm }, 810, 680);
        var supplierVm = Fresh(() => new SupplierListViewModel()); Pump();
        supplierVm.SelectedSupplier = new SupplierListItem { Id = 1, Name = "Uzun Ünvanlı Et Tedarik ve Gıda İşletmesi", TotalDebt = 2350m };
        Pump(); Render("supplier-debt", new SupplierView { DataContext = supplierVm }, 810, 680);
        Render("settings", new SettingsView { DataContext = Fresh(() => new SettingsViewModel()) }, 810, 600);
        var editVm = Fresh(() => new SaleViewModel()); Pump();
        editVm.SelectedProduct = editVm.Products.First(p => p.Name == "Dana kıyma");
        editVm.AddSelectedProductCommand.Execute(null); Pump();
        editVm.DiscountText = "25";
        var editView = new SaleView { DataContext = editVm };
        Render("sale-discount", editView, 810, 600);
        Render("sale-discount-small", editView, 810, 460);
        foreach (var expander in Descendants(editView).OfType<Expander>()) expander.IsExpanded = true;
        Render("sale-edit-expanded", editView, 810, 600);
        editVm.ScanStatusText = "Sepete eklenmedi: Barkod birden fazla ürüne uyuyor. Terazi biçimini kontrol edin.";
        Render("sale-scan-error", editView, 810, 600);
        using (var db = new AppDbContext())
        {
            db.CashRegisterSessions.Single().ClosedAt = DateTime.Now;
            db.SaveChanges();
        }
        var closed = Fresh(() => new SaleViewModel()); Pump();
        Render("sale-cash-closed", new SaleView { DataContext = closed }, 810, 460);
        app.Shutdown();
        Console.WriteLine($"RESULT | layout failures={_failures}");
        return _failures == 0 ? 0 : 1;
    }

    private static int _previewOwner;
    private static T Fresh<T>(Func<T> create)
    {
        // Each scene is an independent form owner; drafts intentionally survive reopening.
        UserContext.SignIn(new User { Username = "preview-" + ++_previewOwner, FullName = "Örnek Yönetici", Role = UserRole.Admin });
        return create();
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame);
    }

    private static void ExpandAll(FrameworkElement view)
    {
        view.Measure(new Size(810, 680)); view.Arrange(new Rect(0, 0, 810, 680)); view.UpdateLayout(); Pump();
        foreach (var expander in Descendants(view).OfType<Expander>()) expander.IsExpanded = true;
        view.UpdateLayout(); Pump();
    }

    private static void Render(string name, FrameworkElement view, int width, int height)
    {
        view.Width = width - view.Margin.Left - view.Margin.Right;
        view.Height = height - view.Margin.Top - view.Margin.Bottom;
        view.Measure(new Size(width, height)); view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout();
        Pump(); view.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(Path.Combine(_output, name + ".png"))) encoder.Save(stream);
        foreach (var button in Descendants(view).OfType<Button>())
        {
            var id = System.Windows.Automation.AutomationProperties.GetAutomationId(button);
            if (button.Content as string is "Yeniden kontrol et" or "Taslağı temizle")
            {
                var draftBounds = button.TransformToAncestor(view).TransformBounds(new Rect(button.RenderSize));
                if (button.IsVisible && (draftBounds.Right > width || draftBounds.Bottom > height || button.ActualWidth < 70))
                { _failures++; Console.WriteLine($"FAIL | {name} draft action clipped"); }
            }
            if (!(id == "BtnLotRelease" && name == "lots-actions") && !(id == "BtnLotDispose" && name == "lots-actions-bottom") && id != "BtnCompleteSale" && id != "BtnPrintLastReceipt" && id != "BtnEditProduct" && id != "BtnDeleteProduct" && id != "BtnSaveCarcass" && id != "BtnSaveStockEntry" && button.Content as string != "Sepeti Temizle") continue;
            var bounds = button.TransformToAncestor(view).TransformBounds(new Rect(button.RenderSize));
            var clipped = bounds.Bottom > height || bounds.Right > width || bounds.Top < 0;
            for (DependencyObject? ancestor = button; ancestor != null && ancestor != view; ancestor = VisualTreeHelper.GetParent(ancestor))
            {
                if (ancestor is not FrameworkElement element) continue;
                var clip = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(element);
                if (clip == null) continue;
                var clipBounds = element.TransformToAncestor(view).TransformBounds(clip.Bounds);
                clipBounds.Inflate(0.5, 0.5);
                clipped |= !clipBounds.Contains(bounds);
            }
            if (clipped) {
                _failures++; Console.WriteLine($"FAIL | {name} action clipped: {id} {button.Content} {bounds}");
            }
            if (id == "BtnCompleteSale" && view.DataContext is SaleViewModel sale &&
                (sale.Cart.Count == 0 || sale.IsCashRegisterClosed) && button.IsEnabled)
            {
                _failures++; Console.WriteLine($"FAIL | {name} invalid checkout is enabled");
            }
        }
        if (view.DataContext is CarcassViewModel carcass && carcass.SelectedBatch != null && carcass.HasBatchCuts)
        {
            var details = Descendants(view).OfType<DataGrid>().Single(grid => ReferenceEquals(grid.ItemsSource, carcass.BatchCuts));
            var row = details.ItemContainerGenerator.ContainerFromIndex(0) as DataGridRow;
            var gridBounds = details.TransformToAncestor(view).TransformBounds(new Rect(details.RenderSize));
            var rowBounds = row?.TransformToAncestor(view).TransformBounds(new Rect(row.RenderSize));
            if (rowBounds == null || rowBounds.Value.Height < 30 || rowBounds.Value.Top < gridBounds.Top || rowBounds.Value.Bottom > gridBounds.Bottom)
            {
                _failures++; Console.WriteLine($"FAIL | {name} first batch cut is hidden or clipped");
            }
        }
        Console.WriteLine("RENDER | " + name);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}

