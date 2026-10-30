using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using KasapPOS.Core;
using KasapPOS.Data;
using KasapPOS.Services;
using KasapPOS.WPF.ViewModels;
using KasapPOS.WPF.Views;
using Microsoft.EntityFrameworkCore;

public static class ReportReview
{
    [STAThread]
    public static int Main(string[] args)
    {
        var output = Path.GetFullPath(args[0]); Directory.CreateDirectory(output);
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", Path.Combine(output, $"review-{Guid.NewGuid():N}.db"));
        using (var db = new AppDbContext())
        {
            DatabaseInitializer.InitializeAsync(db).GetAwaiter().GetResult();
            using var uow = new UnitOfWork(db);
            var category = db.Categories.First();
            var product = new ProductService(uow).CreateProductAsync(new Product { Name = "Örnek dana kıyma", CategoryId = category.Id,
                ProductCode = "preview", Barcode = "preview", SalesPrice = 600, PurchasePrice = 400, StockQuantity = 10 }).GetAwaiter().GetResult();
            var clock = new RenderClock(DateTime.Today.AddDays(-1).AddHours(12)); var service = new SaleService(uow, clock);
            var sale = service.CreateSaleAsync(new Sale { PaymentMethod = PaymentMethod.Kart,
                Items = new List<SaleItem> { new() { ProductId = product.Id, Quantity = 1m, UnitPrice = 600m } } }).GetAwaiter().GetResult();
            clock.Value = DateTime.Today.AddHours(12);
            service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } }).GetAwaiter().GetResult();
        }
        UserContext.SignIn(new User { Username = "preview", FullName = "Örnek yönetici", Role = UserRole.Admin });
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(KasapPOS.WPF.App).TypeHandle);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var sourceText = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "KasapPOS.WPF", "App.xaml"));
        var source = XDocument.Parse(System.Text.RegularExpressions.Regex.Replace(sourceText, "clr-namespace:([^\";]+)", "$0;assembly=KasapPOS.WPF"));
        var resources = source.Root!.Elements().Single().Elements().Single();
        foreach (var attribute in source.Root.Attributes().Where(a => a.IsNamespaceDeclaration)) resources.SetAttributeValue(attribute.Name, attribute.Value);
        app.Resources = (ResourceDictionary)XamlReader.Parse(resources.ToString());
        foreach (var day in new[] { DateTime.Today.AddDays(-1), DateTime.Today })
        {
            var vm = new DashboardViewModel { StartDate = day, EndDate = day }; Load(vm, "LoadDataAsync");
            foreach (var width in new[] { 810, 1170 }) Render($"report-{day:yyyyMMdd}-{width}", new DashboardView { DataContext = vm }, width);
        }
        var finance = new FinanceViewModel { StartDate = DateTime.Today, EndDate = DateTime.Today }; Load(finance, "LoadAsync");
        Render("finance-refund-only", new FinanceView { DataContext = finance }, 1170);
        // Simulate an old file whose refund detail table did not exist.
        using (var db = new AppDbContext())
        {
            db.Database.ExecuteSqlRaw("DROP TABLE SaleRefunds;");
            DatabaseInitializer.InitializeAsync(db).GetAwaiter().GetResult();
        }
        var legacy = new DashboardViewModel { StartDate = DateTime.Today, EndDate = DateTime.Today }; Load(legacy, "LoadDataAsync");
        Render("report-legacy-warning", new DashboardView { DataContext = legacy }, 810);
        legacy.StartDate = null; legacy.EndDate = null; Load(legacy, "LoadDataAsync");
        Render("report-legacy-all-time", new DashboardView { DataContext = legacy }, 810);
        var legacyFinance = new FinanceViewModel { StartDate = null, EndDate = null }; Load(legacyFinance, "LoadAsync");
        Render("finance-legacy-warning", new FinanceView { DataContext = legacyFinance }, 1170);
        app.Shutdown(); return 0;

        void Render(string name, FrameworkElement view, int width)
        {
            const int height = 680;
            view.Width = width; view.Height = height; view.Measure(new Size(width, height));
            view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout();
            var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; }; timer.Start(); Dispatcher.PushFrame(frame); view.UpdateLayout();
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(output, name + ".png")); encoder.Save(stream); Console.WriteLine("RENDER | " + name);
        }
    }
    private static void Load(object vm, string method) => ((Task)vm.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(vm, null)!).GetAwaiter().GetResult();
    private sealed class RenderClock(DateTime value) : TimeProvider
    {
        public DateTime Value { get; set; } = value;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(Value, DateTimeKind.Utc));
    }
}
