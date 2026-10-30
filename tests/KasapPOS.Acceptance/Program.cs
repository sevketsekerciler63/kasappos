using KasapPOS.Core;
using System.IO;
using KasapPOS.Data;
using KasapPOS.Services;
using Microsoft.EntityFrameworkCore;
using KasapPOS.WPF.Services;

if (args is ["--draft-child", var childPath]) { DraftAcceptance.Child(childPath, OnSta); return; }
int passed = 0, failed = 0;
var dataRoot = Path.Combine(AppContext.BaseDirectory, "test-data-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dataRoot);
async Task Run(string name, Func<AppDbContext, UnitOfWork, Product, Customer, Task> test)
{
    UserContext.SignOut();
    var path = Path.Combine(dataRoot, Guid.NewGuid() + ".db");
    using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=" + path).Options);
    await db.Database.EnsureCreatedAsync();
    using var uow = new UnitOfWork(db);
    var category = new Category { Name = "Audit category" };
    db.Categories.Add(category); await db.SaveChangesAsync();
    var product = await new ProductService(uow).CreateProductAsync(new Product { Name = "Audit beef", CategoryId = category.Id, SalesPrice = 600m, PurchasePrice = 400m, StockQuantity = 10m, Barcode = "1234567890128", ProductCode = "audit" });
    var customer = await new CustomerService(uow).CreateCustomerAsync(new Customer { Name = "Audit customer" });
    try { await test(db, uow, product, customer); passed++; Console.WriteLine("PASS | " + name); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL | " + name + " | " + e.GetType().Name + ": " + e.Message); }
}
void Equal(decimal actual, decimal expected) { if (actual != expected) throw new Exception($"Expected {expected}; actual {actual}"); }
async Task Rejected(Func<Task> action) { try { await action(); } catch (ArgumentException) { return; } catch (InvalidOperationException) { return; } throw new Exception("Invalid operation accepted"); }
Sale SaleFor(Product p, PaymentMethod method, decimal quantity = 1m, int? customerId = null, decimal paid = 0m) => new() { PaymentMethod = method, CustomerId = customerId, PaidAmount = paid, Items = new List<SaleItem> { new() { ProductId = p.Id, Quantity = quantity, UnitPrice = 600m } } };
await Run("cash 1.250kg: total, change, stock, payment", async (db, uow, p, c) =>
{
    var sale = await new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Nakit, 1.25m, paid: 800m));
    Equal(sale.TotalAmount, 750m); Equal(sale.ChangeAmount, 50m); Equal(p.StockQuantity, 8.75m); Equal((await db.Payments.SingleAsync()).Amount, 750m);
});
await Run("card sale: total and payment", async (db, uow, p, c) =>
{
    var sale = await new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    Equal(sale.PaidAmount, 600m); Equal((await db.Payments.SingleAsync()).Amount, 600m);
});
await Run("credit + deposit + partial collection", async (db, uow, p, c) =>
{
    await new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Veresiye, customerId: c.Id, paid: 100m));
    Equal(c.TotalDebt, 500m);
    await new CustomerService(uow).RecordPaymentAsync(c.Id, 200m); Equal(c.TotalDebt, 300m);
    Equal((await db.CustomerTransactions.ToListAsync()).Sum(t => t.Amount), 300m);
});
await Run("insufficient stock rollback", async (db, uow, p, c) =>
{
    await Rejected(() => new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart, 11m)));
    Equal(await db.Sales.CountAsync(), 0); Equal((await db.Products.SingleAsync()).StockQuantity, 10);
});
await Run("missing credit customer rolls back stock and sale", async (db, uow, p, c) =>
{
    try { await new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Veresiye, customerId: 99999)); } catch (KeyNotFoundException) { } catch (DbUpdateException) { }
    Equal(await db.Sales.CountAsync(), 0); Equal((await db.Products.SingleAsync()).StockQuantity, 10);
});
await Run("full refund restores stock and nets payment to zero", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Nakit, paid: 600));
    await service.RefundSaleAsync(sale.Id); Equal(p.StockQuantity, 10); Equal((await db.Payments.ToListAsync()).Sum(x => x.Amount), 0);
});
await Run("cash register separates card and credit from cash", async (db, uow, p, c) =>
{
    var register = new CashRegisterService(uow); await register.OpenAsync(100);
    var service = new SaleService(uow);
    await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Nakit, paid: 600));
    await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Veresiye, customerId: c.Id));
    Equal((await register.GetSummaryAsync()).ExpectedCash, 700);
});
await Run("mixed payment must reject a one-cent shortage", async (db, uow, p, c) =>
{
    var sale = SaleFor(p, PaymentMethod.Karma);
    sale.Payments.Add(new Payment { Method = PaymentMethod.Nakit, Amount = 300m });
    sale.Payments.Add(new Payment { Method = PaymentMethod.Kart, Amount = 299.99m });
    await Rejected(() => new SaleService(uow).CreateSaleAsync(sale));
    Equal(await db.Sales.CountAsync(), 0);
    Equal((await db.Products.SingleAsync()).StockQuantity, 10);
});
await Run("valid mixed payment persists exact cash and card totals", async (db, uow, p, c) =>
{
    var sale = SaleFor(p, PaymentMethod.Karma);
    sale.Payments.Add(new Payment { Method = PaymentMethod.Nakit, Amount = 300m });
    sale.Payments.Add(new Payment { Method = PaymentMethod.Kart, Amount = 300m });
    await new SaleService(uow).CreateSaleAsync(sale);
    Equal((await db.Payments.ToListAsync()).Sum(x => x.Amount), 600m);
    Equal(await db.Payments.CountAsync(), 2);
});
await Run("mixed payment rejects a one-cent excess", async (db, uow, p, c) =>
{
    var sale = SaleFor(p, PaymentMethod.Karma);
    sale.Payments.Add(new Payment { Method = PaymentMethod.Nakit, Amount = 300m });
    sale.Payments.Add(new Payment { Method = PaymentMethod.Kart, Amount = 300.01m });
    await Rejected(() => new SaleService(uow).CreateSaleAsync(sale));
});
await Run("mixed payment rejects fractions of a cent", async (db, uow, p, c) =>
{
    var sale = SaleFor(p, PaymentMethod.Karma);
    sale.Payments.Add(new Payment { Method = PaymentMethod.Nakit, Amount = 300.004m });
    sale.Payments.Add(new Payment { Method = PaymentMethod.Kart, Amount = 299.996m });
    await Rejected(() => new SaleService(uow).CreateSaleAsync(sale));
});
await Run("unit product rejects fractional quantity", async (db, uow, p, c) =>
{
    p.Unit = ProductUnit.Adet; await db.SaveChangesAsync();
    await Rejected(() => new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart, 0.5m)));
    Equal(await db.Sales.CountAsync(), 0);
    Equal((await db.Products.SingleAsync()).StockQuantity, 10);
});
await Run("inactive customer rejects new credit", async (db, uow, p, c) =>
{
    c.IsActive = false; await db.SaveChangesAsync();
    await Rejected(() => new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Veresiye, customerId: c.Id)));
    Equal(await db.Sales.CountAsync(), 0);
    Equal((await db.Products.SingleAsync()).StockQuantity, 10);
    Equal((await db.Customers.SingleAsync()).TotalDebt, 0);
});
await Run("priced labels for the same product keep separate cart amounts", (db, uow, p, c) =>
{
    Exception? error = null;
    var thread = new Thread(() =>
    {
        var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
        try
        {
            Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
            var vm = new KasapPOS.WPF.ViewModels.SaleViewModel();
            var add = typeof(KasapPOS.WPF.ViewModels.SaleViewModel).GetMethod("AddProductToCart",
              System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            add.Invoke(vm, new object?[] { p, 1m, 500m });
            add.Invoke(vm, new object?[] { p, 1m, 600m });
            Equal(vm.Cart.Count, 2); Equal(vm.Cart.Sum(x => x.TotalPrice), 1100m);
            add.Invoke(vm, new object?[] { p, 1m, 500m });
            Equal(vm.Cart.Count, 2); Equal(vm.Cart.Sum(x => x.TotalPrice), 1600m);
            vm.MixedCashText = "800";
            vm.MixedCardText = "799,99";
            vm.MixedCashReceivedText = "800";
            if (vm.IsMixedSufficient || vm.MixedDifferenceText == "Tutar tamam.")
                throw new Exception("UI reports an incomplete mixed payment as sufficient");
        }
        catch (Exception e) { error = e; }
        finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
    });
    thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
    if (error != null) throw error;
    return Task.CompletedTask;
});
await Run("backup creation and integrity verification", async (db, uow, p, c) =>
{
    var source = db.Database.GetDbConnection().DataSource;
    var service = new BackupService(source, Path.Combine(dataRoot, "backups"));
    var backup = await service.CreateBackupAsync(BackupKind.Manuel);
    var result = await service.VerifyAsync(backup.FilePath);
    if (!result.IsValid) throw new Exception(result.Message);
    Equal(result.ProductCount, 1);
});
void Check(string name, Action test)
{
    try { test(); passed++; Console.WriteLine("PASS | " + name); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL | " + name + " | " + e.Message); }
}
Check("gram barcode round-trip preserves 1.250kg", () =>
{
    var service = new BarcodeService();
    var code = service.GenerateVariableWeightBarcode("31", 1.25m, 750m);
    var parsed = service.ParseVariableWeightBarcode(code);
    Equal(parsed.Weight ?? -1, 1.25m);
});
Check("kg barcode rejects a fractional weight instead of rounding it", () =>
{
    var service = new BarcodeService("2", "{PLU:6}{WEIGHT:5}", "kg");
    try { service.GenerateVariableWeightBarcode("31", 1.25m, 750m); }
    catch (ArgumentException) { return; }
    throw new Exception("Unrepresentable weight accepted");
});
Check("kg barcode preserves whole kilograms", () =>
{
    var service = new BarcodeService("2", "{PLU:6}{WEIGHT:5}", "kg");
    var code = service.GenerateVariableWeightBarcode("31", 2m, 1200m);
    var parsed = service.ParseVariableWeightBarcode(code);
    Equal(parsed.Weight ?? -1, 2m);
});
Check("weighed label never falls back to a fixed barcode", () =>
{
    var product = new Product { Unit = ProductUnit.Kilogram, PLUCode = "31", Barcode = "1234567890128" };
    var settings = new LabelPrintSettings { ScaleWeightUnit = "kg" };
    try { LabelBarcodeResolver.Resolve(product, 1.25m, 750m, settings, out _); }
    catch (ArgumentException) { return; }
    throw new Exception("Unsafe label accepted");
});
Check("weighed label requires PLU", () =>
{
    var product = new Product { Unit = ProductUnit.Kilogram, Barcode = "1234567890128" };
    try { LabelBarcodeResolver.Resolve(product, 1.25m, 750m, new LabelPrintSettings(), out _); }
    catch (ArgumentException) { return; }
    throw new Exception("Fixed barcode accepted for weighed label");
});
void OnSta(Action action)
{
    Exception? error = null;
    var thread = new Thread(() => { try { action(); } catch (Exception ex) { error = ex; } });
    thread.IsBackground = true;
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    if (!thread.Join(15000)) throw new TimeoutException("STA test did not finish");
    if (error != null) throw error;
}
await Run("D01 barcode ambiguity must not silently pick the wrong product", (db, uow, p, c) =>
{
    p.PLUCode = "12345"; p.StockQuantity = 100m; db.SaveChanges();
    var other = new Product { Name = "Other item", CategoryId = p.CategoryId, PLUCode = "123450", ProductCode = "other", Barcode = "1234567890135", SalesPrice = 900m, StockQuantity = 100m };
    db.Products.Add(other); db.SaveChanges();
    var label = new BarcodeService("2", "{PLU:5}{WEIGHT:5}{FILLER:1}", "g").GenerateVariableWeightBarcode("12345", 1.25m, 750m);
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var vm = new KasapPOS.WPF.ViewModels.SaleViewModel { BarcodeInput = label };
            var method = typeof(KasapPOS.WPF.ViewModels.SaleViewModel).GetMethod("AddByBarcodeAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            ((Task)method.Invoke(vm, null)!).GetAwaiter().GetResult();
            Equal(vm.Cart.Count, 0);
            if (!vm.ScanStatusText.Contains("birden fazla")) throw new Exception("Ambiguity was not explained");
            new AppSettingsService(uow).SetAsync("ScaleAutoDetect", "false").GetAwaiter().GetResult();
            new AppSettingsService(uow).SetAsync("ScaleBarcodeFormat", "{PLU:5}{WEIGHT:5}{FILLER:1}").GetAwaiter().GetResult();
            var configured = new KasapPOS.WPF.ViewModels.SaleViewModel { BarcodeInput = label };
            ((Task)method.Invoke(configured, null)!).GetAwaiter().GetResult();
            Equal(configured.Cart.Single().ProductId, p.Id); Equal(configured.Cart.Single().Quantity, 1.25m);
        });
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
    return Task.CompletedTask;
});
await Run("D02 sold product deletion must not block a legitimate refund", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Nakit, paid: 600));
    await new ProductService(uow).DeleteProductAsync(p.Id);
    await service.RefundSaleAsync(sale.Id);
    Equal((await db.Products.IgnoreQueryFilters().SingleAsync()).StockQuantity, 10);
    var visible = (await new ProductService(uow).GetAllProductsAsync()).Single();
    if (visible.IsActive) throw new Exception("Historical product was enabled for new sales");
});
await Run("D03 unit product must reject fractional refund", async (db, uow, p, c) =>
{
    p.Unit = ProductUnit.Adet; await db.SaveChangesAsync();
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    await Rejected(() => service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } }));
});
await Run("D04 unit product must reject fractional stock receipts", async (db, uow, p, c) =>
{
    p.Unit = ProductUnit.Adet; await db.SaveChangesAsync();
    await Rejected(() => new StockService(uow).ReceiveStockAsync(new[] { new StockEntryLine { ProductId = p.Id, Quantity = 0.5m, UnitCost = 400m } }, "audit", null));
});
await Run("D05 debt balance must match ledger after sub-cent input", async (db, uow, p, c) =>
{
    await Rejected(() => new CustomerService(uow).AddDebtAsync(c.Id, 0.001m));
    Equal(c.TotalDebt, (await db.CustomerTransactions.ToListAsync()).Sum(x => x.Amount));
});
await Run("D06 payment must reject sub-cent collections", async (db, uow, p, c) =>
{
    var service = new CustomerService(uow); await service.AddDebtAsync(c.Id, 600m);
    await Rejected(() => service.RecordPaymentAsync(c.Id, 0.001m));
});
await Run("D07 product unit change must preserve the existing stock unit", async (db, uow, p, c) =>
{
    var replacement = new Product { Id = p.Id, Name = p.Name, CategoryId = p.CategoryId, Barcode = p.Barcode, ProductCode = p.ProductCode, StockQuantity = p.StockQuantity, SalesPrice = p.SalesPrice, PurchasePrice = p.PurchasePrice, Unit = ProductUnit.Adet };
    await Rejected(() => new ProductService(uow).UpdateProductAsync(replacement));
});
await Run("D08 cashier cannot write administrator finance records", async (db, uow, p, c) =>
{
    UserContext.SignIn(new User { Username = "audit-cashier", Role = UserRole.Kasiyer });
    try
    {
        try { await new FinanceService(uow).AddTransactionAsync(new FinanceTransaction { Category = "audit", Amount = 50m, Type = FinanceTransactionType.Gider, AccountType = FinanceAccountType.Kasa }); }
        catch (UnauthorizedAccessException) { return; }
        throw new Exception("Cashier finance mutation accepted by service");
    }
    finally { UserContext.SignOut(); }
});
await Run("D09 partial-refund report must reconcile headline and top-product revenue", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } });
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var vm = new KasapPOS.WPF.ViewModels.DashboardViewModel();
            var method = typeof(KasapPOS.WPF.ViewModels.DashboardViewModel).GetMethod("LoadDataAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            ((Task)method.Invoke(vm, null)!).GetAwaiter().GetResult();
            Console.WriteLine($"OBSERVE D09 | headline={vm.PeriodRevenue}, top-product={vm.TopProducts.Sum(x => x.Revenue)}");
            Equal(vm.TopProducts.Sum(x => x.Revenue), vm.PeriodRevenue);
        });
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});
// D10 event-date regression cases follow the earlier correctness cases below.
await Run("D11 a customer cash sale with change must not create debt on refund", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Nakit, customerId: c.Id, paid: 800m));
    await service.RefundSaleAsync(sale.Id); Equal(c.TotalDebt, 0);
});
await Run("D12 closed-session finance records cannot be silently deleted", async (db, uow, p, c) =>
{
    var register = new CashRegisterService(uow); await register.OpenAsync(100m);
    var finance = new FinanceService(uow);
    var income = await finance.AddTransactionAsync(new FinanceTransaction { Category = "audit", Amount = 50m, Type = FinanceTransactionType.Gelir, AccountType = FinanceAccountType.Kasa });
    var closed = await register.CloseAsync(150m);
    await Rejected(() => finance.DeleteTransactionAsync(income.Id));
});
await Run("D13 actual backup can restore to a separate database", async (db, uow, p, c) =>
{
    var source = db.Database.GetDbConnection().DataSource;
    var backupService = new BackupService(source, Path.Combine(dataRoot, "restore-backups"));
    var backup = await backupService.CreateBackupAsync(BackupKind.Manuel);
    var destination = Path.Combine(dataRoot, Guid.NewGuid() + "-restored.db");
    var restore = new BackupService(destination);
    await restore.RestoreAsync(backup.FilePath, false);
    using var restored = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=" + destination).Options);
    Equal(await restored.Products.CountAsync(), 1); Equal((await restored.Products.SingleAsync()).StockQuantity, 10);
});
await Run("D14 backup validation must reject tables with incompatible column structure", async (db, uow, p, c) =>
{
    var fake = Path.Combine(dataRoot, Guid.NewGuid() + "-wrong-schema.db");
    await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + fake))
    {
        await conn.OpenAsync();
        foreach (var table in new[] { "Products", "Sales", "SaleItems", "Users", "AppSettings" })
        {
            using var cmd = conn.CreateCommand(); cmd.CommandText = $"CREATE TABLE {table} (Id INTEGER);"; await cmd.ExecuteNonQueryAsync();
        }
    }
    var result = await new BackupService(fake).VerifyAsync(fake);
    if (result.IsValid) throw new Exception("Wrong-schema database was accepted as a valid backup");
});
await Run("D15 fresh database initialization is repeatable", async (db, uow, p, c) =>
{
    await DatabaseInitializer.InitializeAsync(db); await DatabaseInitializer.InitializeAsync(db);
    Equal(await db.Products.CountAsync(), 1);
});
await Run("D16 partial credit refund preserves customer credit after later collection", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Veresiye, customerId: c.Id));
    await new CustomerService(uow).RecordPaymentAsync(c.Id, 600m);
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } });
    Equal(c.TotalDebt, -300m);
});
Check("price-only labels cannot derive an old package weight from today's price", () =>
{
    var result = KasapPOS.WPF.Helpers.ScaleSaleCalculator.Resolve(null, 600m, 800m, 1m);
    if (result.Error == null || result.Quantity != 0m) throw new Exception("Unknown weight was estimated");
});
Check("label printing refuses a price-only weight profile", () =>
{
    var product = new Product { Unit = ProductUnit.Kilogram, PLUCode = "31", Barcode = "1234567890128" };
    var settings = new LabelPrintSettings { ScaleFormat = "{PLU:5}{PRICE:6}" };
    try { LabelBarcodeResolver.Resolve(product, 1.25m, 750m, settings, out _); }
    catch (ArgumentException) { return; }
    throw new Exception("Price-only weighed label was accepted");
});
Check("discount cents reconcile over many low-value lines", () =>
{
    var sale = new Sale { TotalAmount = 0.50m, Items = Enumerable.Range(1, 100).Select(i => new SaleItem { Id = i, ProductId = i, Quantity = 1m, TotalPrice = 0.01m }).ToList() };
    var lines = SaleReportLines.Net(sale);
    Equal(lines.Sum(l => l.Revenue), 0.50m);
    if (lines.Any(l => l.Revenue < 0 || l.Revenue > 0.01m)) throw new Exception("Discount cent allocation exceeds line total");
});
await Run("restore startup rejection preserves the current database", async (db, uow, p, c) =>
{
    var source = db.Database.GetDbConnection().DataSource;
    var service = new BackupService(source, Path.Combine(dataRoot, "candidate-backups"));
    var bad = await service.CreateBackupAsync(BackupKind.Manuel);
    await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={bad.FilePath};Pooling=False"))
    {
        await conn.OpenAsync(); using var cmd = conn.CreateCommand(); cmd.CommandText = "ALTER TABLE Products DROP COLUMN PurchasePrice;"; await cmd.ExecuteNonQueryAsync();
    }
    var before = await db.Products.AsNoTracking().Select(item => new { item.Id, item.Name, item.PurchasePrice, item.StockQuantity }).ToListAsync();
    await Rejected(() => service.RestoreAsync(bad.FilePath));
    var after = await db.Products.AsNoTracking().Select(item => new { item.Id, item.Name, item.PurchasePrice, item.StockQuantity }).ToListAsync();
    if (!before.SequenceEqual(after)) throw new Exception("Live data changed before candidate passed startup");
});
await Run("legacy optional columns upgrade only in a restore candidate", async (db, uow, p, c) =>
{
    var service = new BackupService(db.Database.GetDbConnection().DataSource, Path.Combine(dataRoot, "legacy-backups"));
    var old = await service.CreateBackupAsync(BackupKind.Manuel);
    await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={old.FilePath};Pooling=False"))
    {
        await conn.OpenAsync(); using var cmd = conn.CreateCommand(); cmd.CommandText = "ALTER TABLE Products DROP COLUMN Ingredients;"; await cmd.ExecuteNonQueryAsync();
    }
    var before = File.ReadAllBytes(old.FilePath);
    var target = Path.Combine(dataRoot, Guid.NewGuid() + "-legacy-restored.db");
    await new BackupService(target).RestoreAsync(old.FilePath, false);
    using var restored = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=" + target).Options);
    Equal((await restored.Products.SingleAsync()).StockQuantity, 10m);
    if (!before.SequenceEqual(File.ReadAllBytes(old.FilePath))) throw new Exception("Original backup was modified during upgrade");
});
await Run("credit refund keeps a deleted customer balance visible but inactive", async (db, uow, p, c) =>
{
    var saleService = new SaleService(uow); var customers = new CustomerService(uow);
    var sale = await saleService.CreateSaleAsync(SaleFor(p, PaymentMethod.Veresiye, customerId: c.Id));
    await customers.RecordPaymentAsync(c.Id, 600m);
    await customers.DeleteCustomerAsync(c.Id);
    await saleService.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } });
    var visible = (await customers.GetAllCustomersAsync()).Single();
    Equal(visible.TotalDebt, -300m);
    if (visible.IsActive) throw new Exception("Historical card was enabled for new credit sales");
});
await Run("purchase invoice also rejects fractional units", async (db, uow, p, c) =>
{
    p.Unit = ProductUnit.Adet; await db.SaveChangesAsync();
    var suppliers = new SupplierService(uow); var supplier = await suppliers.CreateSupplierAsync(new Supplier { Name = "Audit supplier" });
    await Rejected(() => suppliers.CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = supplier.Id, InvoiceNumber = "audit-fraction" },
        new[] { new PurchaseInvoiceLineInput { ProductId = p.Id, Quantity = 0.5m, UnitCost = 400m } }));
});
await Run("discounted zero-cent remainder can still return its physical stock", async (db, uow, p, c) =>
{
    var service = new SaleService(uow);
    var sale = new Sale
    {
        PaymentMethod = PaymentMethod.Kart,
        DiscountAmount = 0.01m,
        Items = Enumerable.Range(1, 3).Select(_ => new SaleItem { ProductId = p.Id, Quantity = 1m, UnitPrice = 0.01m }).ToList()
    };
    await service.CreateSaleAsync(sale);
    foreach (var item in sale.Items.OrderBy(i => i.Id))
        await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = item.Id, Quantity = 1m } });
    Equal(p.StockQuantity, 10m); Equal(sale.RefundedAmount, sale.TotalAmount);
    Equal((await db.Payments.ToListAsync()).Sum(payment => payment.Amount), 0m);
});
await Run("a tiny remaining quantity is not silently treated as a full refund", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    var item = sale.Items.Single();
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = item.Id, Quantity = 0.9999m } });
    if (sale.Status != SaleStatus.KismiIade) throw new Exception("Remaining stock was rounded away");
    Equal(sale.RefundedAmount, 599.94m);
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = item.Id, Quantity = 0.0001m } });
    Equal(sale.RefundedAmount, 600m); Equal(p.StockQuantity, 10m);
});
await Run("a scale PLU cannot be shadowed by another product's generic code", async (db, uow, p, c) =>
{
    p.PLUCode = "31"; await db.SaveChangesAsync();
    db.Products.Add(new Product { Name = "Other code", CategoryId = p.CategoryId, ProductCode = "31", PLUCode = "99", Barcode = "1234567890135", SalesPrice = 900m, StockQuantity = 10m });
    await db.SaveChangesAsync();
    var service = new BarcodeService(includeFallbackFormats: false);
    var code = service.GenerateVariableWeightBarcode("31", 1.25m, 750m);
    var match = await ScaleBarcodeLookup.FindAsync(new ProductService(uow), service.ParseVariableWeightBarcodes(code));
    Equal(match!.Product.Id, p.Id); Equal(match.Barcode.Weight!.Value, 1.25m);
});
await Run("D10 yesterday's sale stays fixed when a partial refund occurs today", async (db, uow, p, c) =>
{
    var yesterday = DateTime.Today.AddDays(-1);
    var clock = new ReviewClock(yesterday.AddHours(12));
    var service = new SaleService(uow, clock);
    var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    var original = new SalePeriodReport(await service.GetAllSalesAsync(), yesterday, yesterday);
    clock.Set(DateTime.Today.AddHours(12));
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } }, "Örnek iade");
    var all = (await service.GetAllSalesAsync()).ToList();
    var old = new SalePeriodReport(all, yesterday, yesterday);
    var today = new SalePeriodReport(all, DateTime.Today, DateTime.Today);
    Equal(old.Revenue, original.Revenue); Equal(old.Tax, original.Tax); Equal(old.Cost, original.Cost);
    Equal(old.Revenue, 600m); Equal(today.Revenue, -300m); Equal(today.Cost, -200m);
    Equal(today.SalesCount, 0); Equal(today.RefundCount, 1); Equal(today.Lines.Sum(l => l.Quantity), -0.5m);
    Equal(old.Revenue + today.Revenue, new SalePeriodReport(all, null, null).Revenue);
    Equal(await service.GetTotalSalesAsync(yesterday), 600m); Equal(await service.GetTotalSalesAsync(DateTime.Today), -300m);
    var row = await db.SaleRefunds.SingleAsync();
    if (row.OccurredAt != DateTime.Today.AddHours(12) || row.Reason != "Örnek iade" || row.IsLegacy) throw new Exception("Refund timestamp/snapshot missing");
    var financeOld = await new FinanceService(uow).GetSummaryAsync(yesterday, yesterday);
    var financeToday = await new FinanceService(uow).GetSummaryAsync(DateTime.Today, DateTime.Today);
    Equal(financeOld.PeriodNetSales + financeOld.PeriodSalesTax, old.Revenue);
    Equal(financeToday.PeriodNetSales + financeToday.PeriodSalesTax, today.Revenue);
    Equal(financeToday.PeriodCostOfGoods, -200m);
});
foreach (var cancel in new[] { false, true })
    await Run($"D10 full {(cancel ? "cancellation" : "refund")} is reported on its own date", async (db, uow, p, c) =>
    {
        var yesterday = DateTime.Today.AddDays(-1); var clock = new ReviewClock(yesterday.AddHours(10));
        var service = new SaleService(uow, clock); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
        clock.Set(DateTime.Today.AddHours(10));
        if (cancel) await service.CancelSaleAsync(sale.Id); else await service.RefundSaleAsync(sale.Id);
        var sales = (await service.GetAllSalesAsync()).ToList();
        var previous = new SalePeriodReport(sales, yesterday, yesterday); var current = new SalePeriodReport(sales, DateTime.Today, DateTime.Today);
        Equal(previous.Revenue, 600m); Equal(current.Revenue, -600m); Equal(current.Cost, -400m);
        Equal(previous.Tax + current.Tax, 0m); Equal(new SalePeriodReport(sales, null, null).Revenue, 0m);
        Equal((await db.SaleRefunds.ToListAsync()).Sum(r => r.Quantity), 1m);
    });
await Run("D10 repeated refunds retain exact tax and cost cents on separate dates", async (db, uow, p, c) =>
{
    var day = DateTime.Today.AddDays(-3); var clock = new ReviewClock(day.AddHours(11));
    var service = new SaleService(uow, clock); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    clock.Set(day.AddDays(1).AddHours(11));
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.3333m } });
    clock.Set(day.AddDays(2).AddHours(11));
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.6667m } });
    var rows = await db.SaleRefunds.ToListAsync();
    Equal(rows.Count, 2); Equal(rows.Sum(r => r.Amount), 600m); Equal(rows.Sum(r => r.TaxAmount), sale.TaxAmount); Equal(rows.Sum(r => r.CostAmount), 400m);
    Equal(rows.Select(r => r.OperationId).Distinct().Count(), 2);
    var sales = (await service.GetAllSalesAsync()).ToList();
    Equal(new SalePeriodReport(sales, day.AddDays(1), day.AddDays(1)).Revenue, -199.98m);
    Equal(new SalePeriodReport(sales, day.AddDays(2), day.AddDays(2)).Revenue, -400.02m);
    var total = new SalePeriodReport(sales, null, null); Equal(total.Revenue, 0); Equal(total.Tax, 0); Equal(total.Cost, 0);
});
await Run("D10 multi-line mixed-payment refund is one operation and cash follows payment time", async (db, uow, p, c) =>
{
    var day = DateTime.Today.AddDays(-1); var clock = new ReviewClock(day.AddHours(10)); var service = new SaleService(uow, clock);
    var sale = SaleFor(p, PaymentMethod.Karma); sale.Items.Add(new SaleItem { ProductId = p.Id, UnitPrice = 600m, Quantity = 1m });
    sale.Payments.Add(new Payment { Method = PaymentMethod.Nakit, Amount = 400m });
    sale.Payments.Add(new Payment { Method = PaymentMethod.Kart, Amount = 800m });
    await service.CreateSaleAsync(sale);
    var register = new CashRegisterService(uow); await register.OpenAsync(1000m);
    clock.Set(DateTime.Now);
    await service.RefundItemsAsync(sale.Id, sale.Items.Select(item => new SaleRefundLineInput { SaleItemId = item.Id, Quantity = 0.5m }).ToArray());
    var rows = await db.SaleRefunds.ToListAsync(); Equal(rows.Count, 2); Equal(rows.Select(r => r.OperationId).Distinct().Count(), 1);
    var summary = await register.GetSummaryAsync(); Equal(summary.CashSales, 0m); Equal(summary.SaleRefunds, -200m); Equal(summary.ExpectedCash, 800m);
    var report = new SalePeriodReport(await service.GetAllSalesAsync(), DateTime.Today, DateTime.Today);
    Equal(report.RefundCount, 1); Equal(report.Revenue, -600m);
    Equal((await db.Payments.ToListAsync()).Where(pay => pay.IsRefund).Sum(pay => pay.Amount), report.Revenue);
});
await Run("D10 a late refund failure rolls back event, payments, stock and sale totals together", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    await db.Database.ExecuteSqlRawAsync("""
        CREATE TRIGGER RejectRefundAudit BEFORE INSERT ON AuditLogs
        WHEN NEW.ActionName = 'Kısmi Satış İadesi'
        BEGIN SELECT RAISE(ABORT, 'deliberate acceptance failure'); END;
        """);
    var threw = false;
    try { await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } }); }
    catch (DbUpdateException) { threw = true; }
    if (!threw) throw new Exception("Fault trigger was not reached");
    Equal(await db.SaleRefunds.CountAsync(), 0); Equal(await db.Payments.CountAsync(), 1);
    Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 9m);
    Equal((await db.Sales.AsNoTracking().SingleAsync()).RefundedAmount, 0m);
});
await Run("D10 saved refund snapshots cannot be changed or soft-deleted", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    await service.RefundSaleAsync(sale.Id);
    var row = await db.SaleRefunds.SingleAsync(); row.Amount = 1m;
    await Rejected(() => db.SaveChangesAsync()); db.ChangeTracker.Clear();
    row = await db.SaleRefunds.SingleAsync(); row.Amount = 2m;
    await Rejected(() => db.SaveChangesAsync(false)); db.ChangeTracker.Clear();
    await uow.SaleRefunds.DeleteAsync((await db.SaleRefunds.SingleAsync()).Id);
    await Rejected(() => db.SaveChangesAsync()); db.ChangeTracker.Clear();
    Equal((await db.SaleRefunds.SingleAsync()).Amount, 600m);
});
await Run("D10 legacy partial refunds migrate without inventing dates or changing balances", async (db, uow, p, c) =>
{
    var day = DateTime.Today.AddDays(-1); var clock = new ReviewClock(day.AddHours(10)); var service = new SaleService(uow, clock);
    var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart)); clock.Set(DateTime.Today.AddHours(10));
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } });
    await db.Database.ExecuteSqlRawAsync("DROP TABLE SaleRefunds;"); db.ChangeTracker.Clear();
    var stock = (await db.Products.SingleAsync()).StockQuantity;
    await DatabaseInitializer.InitializeAsync(db); await DatabaseInitializer.InitializeAsync(db);
    var migrated = await db.SaleRefunds.SingleAsync();
    if (migrated.OccurredAt.HasValue || !migrated.IsLegacy) throw new Exception("Legacy date was invented");
    Equal(migrated.Amount, 300m); Equal((await db.Products.SingleAsync()).StockQuantity, stock);
    Equal((await db.Payments.ToListAsync()).Sum(pay => pay.Amount), 300m);
    var sales = (await service.GetAllSalesAsync()).ToList();
    Equal(new SalePeriodReport(sales, day, day).Revenue, 600m);
    var today = new SalePeriodReport(sales, DateTime.Today, DateTime.Today);
    Equal(today.Revenue, 0m); Equal(today.UndatedRefundAmount, 300m);
    if (today.HistoryWarning.Length == 0) throw new Exception("Unassigned legacy total was hidden");
    if (!SaleReportExport.ToCsv(today).Contains(today.HistoryWarning)) throw new Exception("CSV omitted the legacy history warning");
    Equal(new SalePeriodReport(sales, null, null).Revenue, 300m);
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } });
    Equal(await db.SaleRefunds.CountAsync(), 2); Equal(new SalePeriodReport(await service.GetAllSalesAsync(), null, null).Revenue, 0m);
});
await Run("D10 legacy full cancellation with empty line counters remains an undated reversal", async (db, uow, p, c) =>
{
    var day = DateTime.Today.AddDays(-1); var service = new SaleService(uow, new ReviewClock(day.AddHours(9)));
    var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart)); sale.Status = SaleStatus.IptalEdildi; sale.CancelledAt = DateTime.Now;
    await db.SaveChangesAsync(); await db.Database.ExecuteSqlRawAsync("DROP TABLE SaleRefunds;"); db.ChangeTracker.Clear();
    await DatabaseInitializer.InitializeAsync(db);
    var row = await db.SaleRefunds.SingleAsync(); Equal(row.Amount, 600m); Equal(row.Quantity, 1m);
    if (row.OccurredAt.HasValue) throw new Exception("CancelledAt was incorrectly promoted to complete refund history");
    var sales = (await service.GetAllSalesAsync()).ToList();
    Equal(new SalePeriodReport(sales, day, day).Revenue, 600m); Equal(new SalePeriodReport(sales, null, null).Revenue, 0m);
});
await Run("D10 legacy backup restores and upgrades only its separate candidate", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    await service.RefundSaleAsync(sale.Id);
    var backup = await new BackupService(db.Database.GetDbConnection().DataSource, Path.Combine(dataRoot, "refund-history-backups")).CreateBackupAsync(BackupKind.Manuel);
    await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={backup.FilePath};Pooling=False"))
    { await conn.OpenAsync(); using var command = conn.CreateCommand(); command.CommandText = "DROP TABLE SaleRefunds;"; await command.ExecuteNonQueryAsync(); }
    var originalBytes = File.ReadAllBytes(backup.FilePath);
    var target = Path.Combine(dataRoot, Guid.NewGuid() + "-refund-upgrade.db"); await new BackupService(target).RestoreAsync(backup.FilePath, false);
    using var restored = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=" + target).Options);
    var row = await restored.SaleRefunds.SingleAsync(); Equal(row.Amount, 600m);
    if (row.OccurredAt.HasValue || !originalBytes.SequenceEqual(File.ReadAllBytes(backup.FilePath))) throw new Exception("Source or legacy date changed");
});
await Run("D10 CSV exports the same signed event totals as the period report", async (db, uow, p, c) =>
{
    var yesterday = DateTime.Today.AddDays(-1); var clock = new ReviewClock(yesterday.AddHours(10)); var service = new SaleService(uow, clock);
    var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart)); clock.Set(DateTime.Today.AddHours(10)); await service.RefundSaleAsync(sale.Id);
    var report = new SalePeriodReport(await service.GetAllSalesAsync(), DateTime.Today, DateTime.Today);
    var csv = SaleReportExport.ToCsv(report); var row = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Single().Split(';');
    Equal(decimal.Parse(row[6], System.Globalization.CultureInfo.GetCultureInfo("tr-TR")), report.Revenue);
    if (row[1] != "İade" || !row[2].StartsWith(DateTime.Today.ToString("dd.MM.yyyy"))) throw new Exception("Export used sale date or stale state");
});
await Run("D10 inclusive day bounds and original cost snapshots survive later product price changes", async (db, uow, p, c) =>
{
    var day = DateTime.Today.AddDays(-1); var clock = new ReviewClock(day.AddHours(23).AddMinutes(59).AddSeconds(59)); var service = new SaleService(uow, clock);
    var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart)); p.PurchasePrice = 999m; await db.SaveChangesAsync();
    clock.Set(DateTime.Today); await service.RefundSaleAsync(sale.Id);
    var sales = (await service.GetAllSalesAsync()).ToList();
    Equal(new SalePeriodReport(sales, day, day).Cost, 400m); Equal(new SalePeriodReport(sales, DateTime.Today, DateTime.Today).Cost, -400m);
    Equal(new SalePeriodReport(sales, day, day).RefundCount, 0); Equal(new SalePeriodReport(sales, DateTime.Today, DateTime.Today).SalesCount, 0);
});
await Run("D10 new sales cannot smuggle in refund history", async (db, uow, p, c) =>
{
    var sale = SaleFor(p, PaymentMethod.Kart); sale.Refunds.Add(new SaleRefund { Amount = 600m });
    await Rejected(() => new SaleService(uow).CreateSaleAsync(sale)); Equal(await db.Sales.CountAsync(), 0);
});
await Run("D10 unallocated legacy refunds remain explicit and cannot cause a guessed second return", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    sale.Status = SaleStatus.KismiIade; sale.RefundedAmount = 100m; await db.SaveChangesAsync();
    await DatabaseInitializer.InitializeAsync(db);
    var report = new SalePeriodReport(await service.GetAllSalesAsync(), null, null);
    Equal(report.Revenue, 500m); Equal(report.UnallocatedRefundAmount, 100m);
    if (!report.HistoryWarning.Contains("dağılımı bilinmiyor")) throw new Exception("Missing legacy breakdown was hidden");
    await Rejected(() => service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } }));
    Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 9m);
});
await Run("D10 dashboard includes refund-only dates with matching product and method totals", async (db, uow, p, c) =>
{
    var day = DateTime.Today.AddDays(-1); var clock = new ReviewClock(day.AddHours(9)); var service = new SaleService(uow, clock);
    var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart)); clock.Set(DateTime.Today.AddHours(9));
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } });
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var vm = new KasapPOS.WPF.ViewModels.DashboardViewModel { StartDate = DateTime.Today, EndDate = DateTime.Today };
            var load = typeof(KasapPOS.WPF.ViewModels.DashboardViewModel).GetMethod("LoadDataAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            ((Task)load.Invoke(vm, null)!).GetAwaiter().GetResult();
            Equal(vm.PeriodRevenue, -300m); Equal(vm.TopProducts.Sum(r => r.Revenue), -300m); Equal(vm.PaymentSummaries.Sum(r => r.Total), -300m);
            Equal(vm.RecentSales.Single().Total, -300m); Equal(vm.TotalRevenue, 300m);
            if (vm.RecentSales.Single().Date?.Date != DateTime.Today) throw new Exception("View shows original sale date for refund");
            vm.StartDate = day; vm.EndDate = day; ((Task)load.Invoke(vm, null)!).GetAwaiter().GetResult();
            Equal(vm.PeriodRevenue, 600m); Equal(vm.TopProducts.Sum(r => r.Revenue), 600m);
        });
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});
await Run("D10 dated credit refunds separate sales revenue, cash repayment and customer credit", async (db, uow, p, c) =>
{
    var day = DateTime.Today.AddDays(-1); var clock = new ReviewClock(day.AddHours(10)); var service = new SaleService(uow, clock);
    var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Veresiye, customerId: c.Id, paid: 100m));
    await new CustomerService(uow).RecordPaymentAsync(c.Id, 500m);
    clock.Set(DateTime.Now);
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } });
    var row = await db.SaleRefunds.SingleAsync(); Equal(row.Amount, 300m); Equal(c.TotalDebt, -250m);
    Equal(-(await db.Payments.ToListAsync()).Where(pay => pay.IsRefund).Sum(pay => pay.Amount), 50m);
    var report = new SalePeriodReport(await service.GetAllSalesAsync(), DateTime.Today, DateTime.Today);
    Equal(report.Revenue, -300m); Equal(report.Cost, -200m);
    Equal((await new FinanceService(uow).GetSummaryAsync(day, day)).PeriodCostOfGoods, 400m);
});
await Run("D10 old-writer gaps after a recorded refund become undated deltas only once", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    var item = sale.Items.Single();
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = item.Id, Quantity = 0.25m } });
    item.RefundedQuantity = 0.5m; item.RefundedAmount = 300m; sale.RefundedAmount = 300m; await db.SaveChangesAsync();
    var live = new SalePeriodReport(await service.GetAllSalesAsync(), null, null);
    Equal(live.Revenue, 300m); Equal(live.UndatedRefundAmount, 150m);
    await DatabaseInitializer.InitializeAsync(db); await DatabaseInitializer.InitializeAsync(db);
    Equal(await db.SaleRefunds.CountAsync(), 2); Equal((await db.SaleRefunds.ToListAsync()).Count(r => !r.OccurredAt.HasValue), 1);
    Equal((await db.SaleRefunds.ToListAsync()).Sum(r => r.TaxAmount), sale.TaxAmount - SaleReportLines.NetTax(sale));
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = item.Id, Quantity = 0.5m } });
    Equal(new SalePeriodReport(await service.GetAllSalesAsync(), null, null).Revenue, 0m);
});
await Run("D10 recorded refunds are not erased when stale counters move backwards", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    var item = sale.Items.Single();
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = item.Id, Quantity = 0.25m } });
    item.RefundedQuantity = 0; item.RefundedAmount = 0; sale.RefundedAmount = 0; await db.SaveChangesAsync();
    var report = new SalePeriodReport(await service.GetAllSalesAsync(), null, null);
    Equal(report.Revenue, 450m); Equal(report.InconsistentRefundCount, 1);
    if (!report.HistoryWarning.Contains("uyuşmuyor")) throw new Exception("Inconsistent source was hidden");
    await Rejected(() => service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = item.Id, Quantity = 0.5m } }));
    Equal(await db.SaleRefunds.CountAsync(), 1);
});
await Run("checkout retry returns the same sale without a second stock or payment movement", async (db, uow, p, c) =>
{
    var key = Guid.NewGuid().ToString("N"); var service = new SaleService(uow);
    Sale Request() { var sale = SaleFor(p, PaymentMethod.Kart); sale.ClientRequestId = key; return sale; }
    var first = await service.CreateSaleAsync(Request()); var again = await service.CreateSaleAsync(Request());
    Equal(first.Id, again.Id); Equal(await db.Sales.CountAsync(), 1); Equal(await db.Payments.CountAsync(), 1);
    Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 9m);
    Equal(await db.StockMovements.CountAsync(m => m.ReferenceType == "Sale"), 1);
    await service.CreateSaleAsync(first); Equal(await db.Sales.CountAsync(), 1);
});
await Run("checkout rejects a different basket using an already committed request id", async (db, uow, p, c) =>
{
    var key = Guid.NewGuid().ToString("N"); var service = new SaleService(uow);
    var first = SaleFor(p, PaymentMethod.Kart); first.ClientRequestId = key; await service.CreateSaleAsync(first);
    var different = SaleFor(p, PaymentMethod.Kart, quantity: 2); different.ClientRequestId = key;
    await Rejected(() => service.CreateSaleAsync(different)); Equal(await db.Sales.CountAsync(), 1);
    Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 9m);
});
await Run("concurrent checkout retries commit only one sale", async (db, uow, p, c) =>
{
    var path = db.Database.GetDbConnection().DataSource; var key = Guid.NewGuid().ToString("N");
    async Task<int> Save()
    {
        using var otherDb = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=" + path).Options);
        using var otherUow = new UnitOfWork(otherDb); var sale = SaleFor(p, PaymentMethod.Kart); sale.ClientRequestId = key;
        return (await new SaleService(otherUow).CreateSaleAsync(sale)).Id;
    }
    var ids = await Task.WhenAll(Task.Run(Save), Task.Run(Save)); Equal(ids[0], ids[1]);
    Equal(await db.Sales.CountAsync(), 1); Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 9m);
});
await Run("legacy database gains checkout columns without inventing old request ids", async (db, uow, p, c) =>
{
    await new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    await db.Database.ExecuteSqlRawAsync("DROP INDEX IX_Sales_ClientRequestId; ALTER TABLE Sales DROP COLUMN ClientRequestId; ALTER TABLE Sales DROP COLUMN RequestFingerprint;");
    db.ChangeTracker.Clear(); await DatabaseInitializer.InitializeAsync(db); await DatabaseInitializer.InitializeAsync(db);
    var sale = await db.Sales.SingleAsync(); if (sale.ClientRequestId != null || sale.RequestFingerprint != null) throw new Exception("Legacy request identity fabricated");
    Equal(sale.TotalAmount, 600m); Equal((await db.Products.SingleAsync()).StockQuantity, 9m);
});
foreach (var fault in new[] { "settings", "printer", "refresh", "ack" })
    await Run($"checkout view survives committed-sale {fault} failure with no sellable cart", async (db, uow, p, c) =>
    {
        var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
        try
        {
            Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
            OnSta(() =>
            {
                var operations = new FaultCheckout { Fault = fault };
                var vm = new KasapPOS.WPF.ViewModels.SaleViewModel(operations); vm.Initialization.GetAwaiter().GetResult();
                vm.Cart.Add(new KasapPOS.WPF.ViewModels.CartItem { ProductId = p.Id, ProductName = p.Name, UnitPrice = 600m, Quantity = 1m, StockQuantity = 10m });
                vm.SelectedPaymentMethod = PaymentMethod.Kart;
                var complete = typeof(KasapPOS.WPF.ViewModels.SaleViewModel).GetMethod("CompleteSaleAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                ((Task)complete.Invoke(vm, null)!).GetAwaiter().GetResult();
                Equal(vm.Cart.Count, 0); if (!vm.CanEditSale) throw new Exception("Checkout stayed locked");
                ((Task)complete.Invoke(vm, null)!).GetAwaiter().GetResult();
            });
            if (fault == "refresh") await db.Database.ExecuteSqlRawAsync("ALTER TABLE Products ADD COLUMN Description TEXT NULL;");
            Equal(await db.Sales.CountAsync(), 1); Equal(await db.Payments.CountAsync(), 1);
            Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 9m);
        }
        finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
    });
await Run("checkout view keeps the same request when commit acknowledgement and lookup both fail", async (db, uow, p, c) =>
{
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var operations = new FaultCheckout { Fault = "uncertain" };
            var vm = new KasapPOS.WPF.ViewModels.SaleViewModel(operations); vm.Initialization.GetAwaiter().GetResult();
            vm.Cart.Add(new KasapPOS.WPF.ViewModels.CartItem { ProductId = p.Id, ProductName = p.Name, UnitPrice = 600m, Quantity = 1m, StockQuantity = 10m }); vm.SelectedPaymentMethod = PaymentMethod.Kart;
            var complete = typeof(KasapPOS.WPF.ViewModels.SaleViewModel).GetMethod("CompleteSaleAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            ((Task)complete.Invoke(vm, null)!).GetAwaiter().GetResult(); Equal(vm.Cart.Count, 1);
            operations.Fault = "none"; ((Task)complete.Invoke(vm, null)!).GetAwaiter().GetResult(); Equal(vm.Cart.Count, 0);
        });
        Equal(await db.Sales.CountAsync(), 1); Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 9m);
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});
await Run("checkout view ignores a second click while saving", async (db, uow, p, c) =>
{
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var operations = new FaultCheckout { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
            var vm = new KasapPOS.WPF.ViewModels.SaleViewModel(operations); vm.Initialization.GetAwaiter().GetResult();
            vm.Cart.Add(new KasapPOS.WPF.ViewModels.CartItem { ProductId = p.Id, ProductName = p.Name, UnitPrice = 600m, Quantity = 1m, StockQuantity = 10m }); vm.SelectedPaymentMethod = PaymentMethod.Kart;
            var complete = typeof(KasapPOS.WPF.ViewModels.SaleViewModel).GetMethod("CompleteSaleAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var first = (Task)complete.Invoke(vm, null)!;
            ((Task)complete.Invoke(vm, null)!).GetAwaiter().GetResult(); Equal(operations.SaveCalls, 1);
            operations.Gate.SetResult(); first.GetAwaiter().GetResult(); Equal(vm.Cart.Count, 0);
        });
        Equal(await db.Sales.CountAsync(), 1); Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 9m);
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});
await Run("checkout keeps an edited uncertain basket separate from the earlier committed sale", async (db, uow, p, c) =>
{
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var operations = new FaultCheckout { Fault = "uncertain" };
            var vm = new KasapPOS.WPF.ViewModels.SaleViewModel(operations); vm.Initialization.GetAwaiter().GetResult();
            vm.Cart.Add(new KasapPOS.WPF.ViewModels.CartItem { ProductId = p.Id, ProductName = p.Name, UnitPrice = 600m, Quantity = 1m, StockQuantity = 10m }); vm.SelectedPaymentMethod = PaymentMethod.Kart;
            var complete = typeof(KasapPOS.WPF.ViewModels.SaleViewModel).GetMethod("CompleteSaleAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            ((Task)complete.Invoke(vm, null)!).GetAwaiter().GetResult();
            vm.Cart.Single().Quantity = 2m; operations.Fault = "none";
            ((Task)complete.Invoke(vm, null)!).GetAwaiter().GetResult();
            Equal(vm.Cart.Single().Quantity, 2m); if (!vm.HasScanError || !vm.ScanStatusText.Contains("Değiştirilen sepet korundu")) throw new Exception("Edited basket was presented as sold");
        });
        Equal(await db.Sales.CountAsync(), 1); Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 9m);
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});
await Run("stock entry clears completed lines so a queued second save cannot receive again", async (db, uow, p, c) =>
{
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var vm = new KasapPOS.WPF.ViewModels.StockEntryViewModel();
            var load = vm.GetType().GetMethod("LoadProductsAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            ((Task)load.Invoke(vm, new object[] { true })!).GetAwaiter().GetResult();
            vm.Lines.Single().QuantityText = "2"; vm.Lines.Single().UnitCostText = "400";
            var save = vm.GetType().GetMethod("SaveGuardedAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            ((Task)save.Invoke(vm, null)!).GetAwaiter().GetResult(); Equal(vm.Lines.Count, 0);
            ((Task)save.Invoke(vm, null)!).GetAwaiter().GetResult();
            if (!vm.CanEdit) throw new Exception("Stock editor stayed locked");
        });
        Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 12m);
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});
await Run("stock summary keeps kilogram and unit quantities separate", async (db, uow, p, c) =>
{
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var vm = new KasapPOS.WPF.ViewModels.StockEntryViewModel();
            vm.Lines.Clear();
            vm.Lines.Add(new KasapPOS.WPF.ViewModels.StockEntryLineRow { ProductId = p.Id, Unit = "kg", QuantityText = "1" });
            vm.Lines.Add(new KasapPOS.WPF.ViewModels.StockEntryLineRow { ProductId = p.Id, Unit = "adet", QuantityText = "2" });
            if (!vm.QuantitySummary.Contains("kg") || !vm.QuantitySummary.Contains("adet") || vm.SummaryText.Contains("3,000 birim")) throw new Exception("Incompatible stock units added together");
        });
        await Task.CompletedTask;
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});

await Run("customer collection replay after full settlement writes money only once", async (db, uow, p, c) =>
{
    var service = new CustomerService(uow); await service.AddDebtAsync(c.Id, 100m);
    var key = Guid.NewGuid().ToString("N");
    await service.RecordPaymentAsync(c.Id, 100m, PaymentMethod.Nakit, requestId: key);
    using var other = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(db.Database.GetConnectionString()).Options);
    using var otherUow = new UnitOfWork(other);
    await new CustomerService(otherUow).RecordPaymentAsync(c.Id, 100.00m, PaymentMethod.Nakit, requestId: key);
    Equal(await db.Payments.CountAsync(), 1); Equal(await db.OperationReceipts.CountAsync(), 1);
    Equal((await db.Customers.AsNoTracking().SingleAsync()).TotalDebt, 0);
    await Rejected(() => service.RecordPaymentAsync(c.Id, 99m, PaymentMethod.Nakit, requestId: key));
    await Rejected(() => service.RecordPaymentAsync(c.Id, 100m, PaymentMethod.Kart, requestId: key));
});
await Run("manual debt replay and cross-operation request reuse cannot add a second debt", async (db, uow, p, c) =>
{
    var service = new CustomerService(uow); var key = Guid.NewGuid().ToString("N");
    await service.AddDebtAsync(c.Id, 100m, key); await service.AddDebtAsync(c.Id, 100m, key);
    await Rejected(() => service.RecordPaymentAsync(c.Id, 100m, PaymentMethod.Nakit, requestId: key));
    Equal(c.TotalDebt, 100); Equal(await db.CustomerTransactions.CountAsync(), 1);
});
await Run("customer credit repayment replay after settlement cannot pay twice", async (db, uow, p, c) =>
{
    c.TotalDebt = -100m; await db.SaveChangesAsync();
    var service = new CustomerService(uow); var key = Guid.NewGuid().ToString("N");
    await service.PayCustomerCreditAsync(c.Id, 100m, PaymentMethod.Kart, requestId: key);
    await service.PayCustomerCreditAsync(c.Id, 100m, PaymentMethod.Kart, requestId: key);
    Equal(c.TotalDebt, 0); Equal((await db.Payments.SingleAsync()).Amount, -100);
    Equal(await db.CustomerTransactions.CountAsync(), 1);
});
await Run("customer collection reloads a stale tracked balance before validation", async (db, uow, p, c) =>
{
    c.TotalDebt = 100m; await db.SaveChangesAsync();
    await db.Database.ExecuteSqlRawAsync("UPDATE Customers SET TotalDebt = '20.0';");
    await Rejected(() => new CustomerService(uow).RecordPaymentAsync(c.Id, 50m));
    Equal(await db.Payments.CountAsync(), 0); Equal((await db.Customers.AsNoTracking().SingleAsync()).TotalDebt, 20);
});
await Run("customer credit payment reloads a stale credit before validation", async (db, uow, p, c) =>
{
    c.TotalDebt = -100m; await db.SaveChangesAsync();
    await db.Database.ExecuteSqlRawAsync("UPDATE Customers SET TotalDebt = '-20.0';");
    await Rejected(() => new CustomerService(uow).PayCustomerCreditAsync(c.Id, 50m, PaymentMethod.Nakit));
    Equal(await db.Payments.CountAsync(), 0); Equal((await db.Customers.AsNoTracking().SingleAsync()).TotalDebt, -20);
});
await Run("supplier payment replay after settlement keeps one ledger and audit entry", async (db, uow, p, c) =>
{
    var supplier = new Supplier { Name = "Supplier", TotalDebt = 100m }; db.Suppliers.Add(supplier); await db.SaveChangesAsync();
    var service = new SupplierService(uow); var key = Guid.NewGuid().ToString("N");
    await service.RecordPaymentAsync(supplier.Id, 100m, PaymentMethod.Nakit, requestId: key);
    await service.RecordPaymentAsync(supplier.Id, 100m, PaymentMethod.Nakit, requestId: key);
    Equal(supplier.TotalDebt, 0); Equal(await db.SupplierTransactions.CountAsync(), 1);
    Equal(await db.AuditLogs.CountAsync(x => x.ActionName == "Tedarikçi Ödemesi"), 1);
    await Rejected(() => service.RecordPaymentAsync(supplier.Id, 99m, PaymentMethod.Nakit, requestId: key));
});
await Run("supplier payment reloads a stale debt before validation", async (db, uow, p, c) =>
{
    var supplier = new Supplier { Name = "Supplier", TotalDebt = 100m }; db.Suppliers.Add(supplier); await db.SaveChangesAsync();
    await db.Database.ExecuteSqlRawAsync("UPDATE Suppliers SET TotalDebt = '20.0';");
    await Rejected(() => new SupplierService(uow).RecordPaymentAsync(supplier.Id, 50m, PaymentMethod.Nakit));
    Equal(await db.SupplierTransactions.CountAsync(), 0); Equal((await db.Suppliers.AsNoTracking().SingleAsync()).TotalDebt, 20);
});
foreach (var kind in new[] { "collection", "credit", "supplier", "invoice", "carcass" })
await Run(kind + " late audit failure rolls back balance stock ledger and receipt together", async (db, uow, p, c) =>
{
    c.TotalDebt = kind == "credit" ? -100m : 100m;
    var supplier = new Supplier { Name = "Supplier", TotalDebt = 100m }; db.Suppliers.Add(supplier); await db.SaveChangesAsync();
    var key = Guid.NewGuid().ToString("N");
    async Task Apply()
    {
        if (kind == "collection") await new CustomerService(uow).RecordPaymentAsync(c.Id, 50m, PaymentMethod.Nakit, requestId: key);
        if (kind == "credit") await new CustomerService(uow).PayCustomerCreditAsync(c.Id, 50m, PaymentMethod.Nakit, requestId: key);
        if (kind == "supplier") await new SupplierService(uow).RecordPaymentAsync(supplier.Id, 50m, PaymentMethod.Nakit, requestId: key);
        if (kind == "invoice") await new SupplierService(uow).CreatePurchaseInvoiceAsync(
            new PurchaseInvoice { SupplierId = supplier.Id, InvoiceDate = DateTime.Today },
            new[] { new PurchaseInvoiceLineInput { ProductId = p.Id, Quantity = 2m, UnitCost = 400m } }, requestId: key);
        if (kind == "carcass") await new CarcassService(uow).CreateBatchAsync(
            new CarcassBatch { CarcassType = "Dana", GrossWeight = 3m, PurchasePricePerKg = 300m, EntryDate = DateTime.Today },
            new[] { new CarcassCutInput { ProductId = p.Id, Weight = 2m } }, key);
    }
    await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailAudit BEFORE INSERT ON AuditLogs BEGIN SELECT RAISE(ABORT, 'injected audit failure'); END;");
    try { await Apply(); throw new Exception("Injected failure was ignored"); } catch (DbUpdateException) { }
    Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 10);
    Equal((await db.Customers.AsNoTracking().SingleAsync()).TotalDebt, kind == "credit" ? -100 : 100);
    Equal((await db.Suppliers.AsNoTracking().SingleAsync()).TotalDebt, 100);
    Equal(await db.Payments.CountAsync(), 0); Equal(await db.CustomerTransactions.CountAsync(), 0);
    Equal(await db.SupplierTransactions.CountAsync(), 0); Equal(await db.PurchaseInvoices.CountAsync(), 0);
    Equal(await db.CarcassBatches.CountAsync(), 0); Equal(await db.OperationReceipts.CountAsync(), 0);
    await db.Database.ExecuteSqlRawAsync("DROP TRIGGER FailAudit;");
    await Apply(); await Apply(); Equal(await db.OperationReceipts.CountAsync(), 1);
});
await Run("invoice retry returns original generated document and never restocks after cancellation", async (db, uow, p, c) =>
{
    var supplier = new Supplier { Name = "Supplier" }; db.Suppliers.Add(supplier); await db.SaveChangesAsync();
    var key = Guid.NewGuid().ToString("N"); var service = new SupplierService(uow);
    PurchaseInvoice Input() => new() { SupplierId = supplier.Id, InvoiceDate = DateTime.Today, PaidAmount = 100m, PaymentMethod = PaymentMethod.Kart };
    var lines = new[] { new PurchaseInvoiceLineInput { ProductId = p.Id, Quantity = 2m, UnitCost = 400m, VatRate = 1m } };
    var input = Input(); var saved = await service.CreatePurchaseInvoiceAsync(input, lines, requestId: key);
    Equal((await service.CreatePurchaseInvoiceAsync(Input(), lines, requestId: key)).Id, saved.Id);
    Equal((await service.CreatePurchaseInvoiceAsync(input, lines, requestId: key)).Id, saved.Id);
    Equal(p.StockQuantity, 12); Equal(supplier.TotalDebt, 708); Equal(await db.SupplierTransactions.CountAsync(), 2);
    lines[0].Quantity = 3;
    await Rejected(() => service.CreatePurchaseInvoiceAsync(Input(), lines, requestId: key)); lines[0].Quantity = 2;
    await service.CancelPurchaseInvoiceAsync(saved.Id, "test");
    var replay = await service.CreatePurchaseInvoiceAsync(Input(), lines, requestId: key);
    if (replay.Status != PurchaseInvoiceStatus.IptalEdildi) throw new Exception("Cancelled invoice resurrected");
    Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 10); Equal(await db.PurchaseInvoices.CountAsync(), 1);
});
await Run("carcass retry returns generated batch once and rejects changed cuts", async (db, uow, p, c) =>
{
    CarcassBatch Input() => new() { CarcassType = "Dana", EntryDate = DateTime.Today, GrossWeight = 3, PurchasePricePerKg = 300 };
    var cuts = new[] { new CarcassCutInput { ProductId = p.Id, Weight = 2 } };
    var service = new CarcassService(uow); var key = Guid.NewGuid().ToString("N"); var input = Input();
    var saved = await service.CreateBatchAsync(input, cuts, key);
    Equal((await service.CreateBatchAsync(Input(), cuts, key)).Id, saved.Id);
    Equal((await service.CreateBatchAsync(input, cuts, key)).Id, saved.Id);
    Equal(p.StockQuantity, 12); Equal(await db.CarcassCuts.CountAsync(), 1);
    cuts[0].Weight = 1; await Rejected(() => service.CreateBatchAsync(Input(), cuts, key)); cuts[0].Weight = 2;
    await service.CancelBatchAsync(saved.Id, "test");
    if (!(await service.CreateBatchAsync(Input(), cuts, key)).IsCancelled) throw new Exception("Cancelled batch resurrected");
    Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 10); Equal(await db.CarcassBatches.CountAsync(), 1);
});
await Run("invoice stock cost and debt use fresh cards inside the transaction", async (db, uow, p, c) =>
{
    var supplier = new Supplier { Name = "Supplier", TotalDebt = 100 }; db.Suppliers.Add(supplier); await db.SaveChangesAsync();
    await db.Database.ExecuteSqlRawAsync("UPDATE Suppliers SET TotalDebt = '200.0';");
    using (var other = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(db.Database.GetConnectionString()).Options))
    using (var otherUow = new UnitOfWork(other))
    {
        await new ProductService(otherUow).UpdateStockAsync(p.Id, 10m, "Giris");
        var changed = await other.Products.SingleAsync(); changed.PurchasePrice = 500m; await other.SaveChangesAsync();
    }
    await new SupplierService(uow).CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = supplier.Id },
        new[] { new PurchaseInvoiceLineInput { ProductId = p.Id, Quantity = 2m, UnitCost = 600m } });
    Equal(p.StockQuantity, 22); Equal(p.PurchasePrice, 509.0909m); Equal(supplier.TotalDebt, 1400);
});
await Run("incoming quantities cannot round to zero or drift from their stock movements", async (db, uow, p, c) =>
{
    var supplier = new Supplier { Name = "Supplier" }; db.Suppliers.Add(supplier); await db.SaveChangesAsync();
    await Rejected(() => new SupplierService(uow).CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = supplier.Id },
        new[] { new PurchaseInvoiceLineInput { ProductId = p.Id, Quantity = 0.00001m, UnitCost = 400m } }));
    await Rejected(() => new CarcassService(uow).CreateBatchAsync(new CarcassBatch { CarcassType = "Dana", GrossWeight = 1, PurchasePricePerKg = 400 },
        new[] { new CarcassCutInput { ProductId = p.Id, Weight = 0.00001m } }));
    Equal(p.StockQuantity, 10); Equal(await db.PurchaseInvoices.CountAsync(), 0); Equal(await db.CarcassBatches.CountAsync(), 0);
});
await Run("operation receipts survive repeated legacy schema upgrade and are append only", async (db, uow, p, c) =>
{
    await db.Database.ExecuteSqlRawAsync("DROP TABLE OperationReceipts;");
    await DatabaseInitializer.InitializeAsync(db); await DatabaseInitializer.InitializeAsync(db);
    await new CustomerService(uow).AddDebtAsync(c.Id, 10, Guid.NewGuid().ToString("N"));
    var receipt = await db.OperationReceipts.SingleAsync(); receipt.IsDeleted = true;
    await Rejected(() => db.SaveChangesAsync()); db.ChangeTracker.Clear();
    Equal(await db.OperationReceipts.CountAsync(r => !r.IsDeleted), 1);
});
await Run("concurrent duplicate collections commit one payment", async (db, uow, p, c) =>
{
    await new CustomerService(uow).AddDebtAsync(c.Id, 100m);
    var connection = db.Database.GetConnectionString(); var key = Guid.NewGuid().ToString("N");
    async Task Apply()
    {
        using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        using var unit = new UnitOfWork(context);
        await new CustomerService(unit).RecordPaymentAsync(c.Id, 100m, PaymentMethod.Nakit, requestId: key);
    }
    await Task.WhenAll(Task.Run(Apply), Task.Run(Apply));
    Equal(await db.Payments.CountAsync(), 1); Equal((await db.Customers.AsNoTracking().SingleAsync()).TotalDebt, 0);
});
await Run("concurrent distinct collections cannot exceed the available debt", async (db, uow, p, c) =>
{
    await new CustomerService(uow).AddDebtAsync(c.Id, 100m);
    var connection = db.Database.GetConnectionString();
    async Task<bool> Apply()
    {
        using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        using var unit = new UnitOfWork(context);
        try { await new CustomerService(unit).RecordPaymentAsync(c.Id, 70m, PaymentMethod.Nakit, requestId: Guid.NewGuid().ToString("N")); return true; }
        catch (InvalidOperationException) { return false; }
    }
    var results = await Task.WhenAll(Task.Run(Apply), Task.Run(Apply));
    Equal(results.Count(x => x), 1); Equal(await db.Payments.CountAsync(), 1);
    Equal((await db.Customers.AsNoTracking().SingleAsync()).TotalDebt, 30);
});

foreach (var kind in new[] { "collection", "credit", "supplier", "invoice", "carcass" })
await Run(kind + " real form ignores double click and retries lost acknowledgement with the same key", async (db, uow, p, c) =>
{
    c.TotalDebt = kind == "credit" ? -100m : 100m;
    var supplier = new Supplier { Name = "Supplier", TotalDebt = 100m }; db.Suppliers.Add(supplier); await db.SaveChangesAsync();
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var fault = new FaultInternalWrite { Gate = new TaskCompletionSource(), LoseAcknowledgement = true };
            object vm; string method; Action cleared;
            if (kind is "collection" or "credit")
            {
                var form = new KasapPOS.WPF.ViewModels.CustomerListViewModel(fault);
                form.SelectedCustomer = form.Customers.Single(); form.PaymentAmountText = "50";
                vm = form; method = kind == "collection" ? "CollectPaymentAsync" : "PayCreditAsync";
                cleared = () => { if (form.PaymentAmountText != "") throw new Exception("Completed payment retained"); };
            }
            else if (kind == "supplier")
            {
                var form = new KasapPOS.WPF.ViewModels.SupplierListViewModel(fault);
                form.SelectedSupplier = form.Suppliers.Single(); form.PaymentAmountText = "50";
                vm = form; method = "RecordPaymentAsync";
                cleared = () => { if (form.PaymentAmountText != "") throw new Exception("Completed payment retained"); };
            }
            else if (kind == "invoice")
            {
                var form = new KasapPOS.WPF.ViewModels.PurchaseInvoiceViewModel(fault);
                form.Lines.Single().QuantityText = "2"; form.Lines.Single().UnitCostText = "400";
                vm = form; method = "SaveAsync";
                cleared = () => Equal(form.Lines.Count, 0);
            }
            else
            {
                var form = new KasapPOS.WPF.ViewModels.CarcassViewModel(fault);
                form.UseInvoiceSource = false;
                form.CarcassTypeText = "Dana"; form.GrossWeightText = "3"; form.PurchasePricePerKgText = "300";
                form.Cuts.Single().WeightText = "2";
                vm = form; method = "SaveAsync";
                cleared = () => Equal(form.Cuts.Count, 0);
            }
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var key = vm.GetType().GetField("_requestId", flags)!;
            var initialKey = (string)key.GetValue(vm)!;
            Task Save() => (Task)vm.GetType().GetMethod(method, flags)!.Invoke(vm, null)!;
            var first = Save(); Save().GetAwaiter().GetResult(); Equal(fault.Calls, 1);
            fault.Gate.SetResult(); first.GetAwaiter().GetResult();
            if ((string)key.GetValue(vm)! != initialKey) throw new Exception("Uncertain form discarded its request ID");
            if (!(bool)vm.GetType().GetProperty("CanEdit")!.GetValue(vm)!) throw new Exception("Form stayed locked after failure");
            fault.Gate = null; fault.LoseAcknowledgement = false;
            Save().GetAwaiter().GetResult(); cleared(); Save().GetAwaiter().GetResult();
            Equal(fault.Calls, 2);
            if ((string)key.GetValue(vm)! == initialKey) throw new Exception("Completed form did not start a new request");
        });
        Equal(await db.OperationReceipts.CountAsync(), 1);
        Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, kind is "invoice" or "carcass" ? 12 : 10);
        Equal(await db.Payments.CountAsync(), kind is "collection" or "credit" ? 1 : 0);
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});
foreach (var kind in new[] { "invoice", "carcass" })
await Run(kind + " concurrent cancellation cannot remove stock twice", async (db, uow, p, c) =>
{
    int id;
    if (kind == "invoice")
    {
        var supplier = new Supplier { Name = "Supplier" }; db.Suppliers.Add(supplier); await db.SaveChangesAsync();
        id = (await new SupplierService(uow).CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = supplier.Id },
            new[] { new PurchaseInvoiceLineInput { ProductId = p.Id, Quantity = 2m, UnitCost = 400m } })).Id;
    }
    else id = (await new CarcassService(uow).CreateBatchAsync(new CarcassBatch { CarcassType = "Dana", GrossWeight = 3, PurchasePricePerKg = 300 },
        new[] { new CarcassCutInput { ProductId = p.Id, Weight = 2m } })).Id;
    var connection = db.Database.GetConnectionString();
    async Task<bool> Cancel()
    {
        using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        using var unit = new UnitOfWork(context);
        // Deliberately preload the document before the cancellation transaction.
        if (kind == "invoice") await unit.PurchaseInvoices.GetByIdAsync(id);
        else await unit.CarcassBatches.GetByIdAsync(id);
        try
        {
            if (kind == "invoice") await new SupplierService(unit).CancelPurchaseInvoiceAsync(id, "test");
            else await new CarcassService(unit).CancelBatchAsync(id, "test");
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }
    var results = await Task.WhenAll(Task.Run(Cancel), Task.Run(Cancel));
    Equal(results.Count(x => x), 1); Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 10);
    Equal(await db.StockMovements.CountAsync(m => m.ReferenceType == (kind == "invoice" ? "PurchaseCancel" : "CarcassCancel")), 1);
});
await Run("receipt write failure rolls back the already saved invoice audit and inventory", async (db, uow, p, c) =>
{
    var supplier = new Supplier { Name = "Supplier" }; db.Suppliers.Add(supplier); await db.SaveChangesAsync();
    await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailReceipt BEFORE INSERT ON OperationReceipts BEGIN SELECT RAISE(ABORT, 'injected receipt failure'); END;");
    try
    {
        await new SupplierService(uow).CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = supplier.Id },
            new[] { new PurchaseInvoiceLineInput { ProductId = p.Id, Quantity = 2m, UnitCost = 400m } }, requestId: Guid.NewGuid().ToString("N"));
        throw new Exception("Injected receipt failure ignored");
    }
    catch (DbUpdateException) { }
    Equal(await db.PurchaseInvoices.CountAsync(), 0); Equal(await db.AuditLogs.CountAsync(), 1);
    Equal(await db.StockMovements.CountAsync(), 0); Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 10);
    Equal((await db.Suppliers.AsNoTracking().SingleAsync()).TotalDebt, 0);
});

foreach (var kind in new[] { "invoice", "carcass" })
await Run(kind + " cancellation preserves later costs when stock returns to the same quantity", async (db, uow, p, c) =>
{
    var supplier = new Supplier { Name = "Supplier" }; db.Suppliers.Add(supplier); await db.SaveChangesAsync();
    var service = new SupplierService(uow); int id;
    if (kind == "invoice") id = (await service.CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = supplier.Id },
        new[] { new PurchaseInvoiceLineInput { ProductId = p.Id, Quantity = 2m, UnitCost = 600m } })).Id;
    else id = (await new CarcassService(uow).CreateBatchAsync(new CarcassBatch { CarcassType = "Dana", GrossWeight = 2m, PurchasePricePerKg = 600m },
        new[] { new CarcassCutInput { ProductId = p.Id, Weight = 2m } })).Id;
    await new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart, 2));
    await service.CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = supplier.Id },
        new[] { new PurchaseInvoiceLineInput { ProductId = p.Id, Quantity = 2m, UnitCost = 800m } });
    Equal(p.StockQuantity, 12);
    var expected = Math.Round(Math.Round(p.StockQuantity * p.PurchasePrice - 1200m, 4) / 10m, 4);
    if (kind == "invoice") await service.CancelPurchaseInvoiceAsync(id, "test");
    else await new CarcassService(uow).CancelBatchAsync(id, "test");
    Equal(p.StockQuantity, 10); Equal(p.PurchasePrice, expected);
    if (p.PurchasePrice == 400m) throw new Exception("Later stock costs were overwritten by the original snapshot");
});

foreach (var kind in new[] { "invoice", "carcass" })
await Run(kind + " zero cost receipts preserve inventory value and immediate cancellation restores exact cost", async (db, uow, p, c) =>
{
    int id;
    if (kind == "invoice")
    {
        var supplier = new Supplier { Name = "Supplier" }; db.Suppliers.Add(supplier); await db.SaveChangesAsync();
        id = (await new SupplierService(uow).CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = supplier.Id },
            new[] { new PurchaseInvoiceLineInput { ProductId = p.Id, Quantity = 2m, UnitCost = 0m } })).Id;
    }
    else id = (await new CarcassService(uow).CreateBatchAsync(new CarcassBatch { CarcassType = "Dana", GrossWeight = 2m, PurchasePricePerKg = 0m },
        new[] { new CarcassCutInput { ProductId = p.Id, Weight = 2m } })).Id;
    Equal(p.StockQuantity, 12); Equal(p.PurchasePrice, 333.3333m);
    if (kind == "invoice") await new SupplierService(uow).CancelPurchaseInvoiceAsync(id, "test");
    else await new CarcassService(uow).CancelBatchAsync(id, "test");
    Equal(p.StockQuantity, 10); Equal(p.PurchasePrice, 400);
});

async Task<(Supplier Supplier, Product Raw, PurchaseInvoice Invoice)> LinkedFixture(AppDbContext db, UnitOfWork uow, Product output)
{
    var supplier = await new SupplierService(uow).CreateSupplierAsync(new Supplier { Name = "Faturalı karkas tedarikçisi" });
    var raw = await new ProductService(uow).CreateProductAsync(new Product
    {
        Name = "Ham dana karkas", CategoryId = output.CategoryId, Unit = ProductUnit.Kilogram,
        StockQuantity = 0, SalesPrice = 600m, Barcode = "1234567890135", ProductCode = "raw"
    });
    var invoice = await new SupplierService(uow).CreatePurchaseInvoiceAsync(new PurchaseInvoice
        { SupplierId = supplier.Id, InvoiceNumber = "RAW-001", InvoiceDate = DateTime.Today },
        new[] { new PurchaseInvoiceLineInput { ProductId = raw.Id, Quantity = 10m, UnitCost = 300m } });
    return (supplier, raw, invoice);
}
CarcassBatch LinkedBatch(int lineId, decimal gross) => new()
{
    PurchaseInvoiceItemId = lineId, CarcassType = "Dana", EntryDate = DateTime.Today,
    GrossWeight = gross, PurchasePricePerKg = 999m, SupplierName = "caller cannot override invoice supplier"
};
CarcassCutInput[] LinkedCuts(Product output, decimal weight) => [new() { ProductId = output.Id, Weight = weight }];

await Run("linked processing consumes invoice stock and creates no second supplier debt", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var line = f.Invoice.Items.Single();
    var beforeDebt = f.Supplier.TotalDebt; var transactions = await db.SupplierTransactions.CountAsync();
    var batch = await new CarcassService(uow).CreateBatchAsync(LinkedBatch(line.Id, 10m), LinkedCuts(p, 8m), Guid.NewGuid().ToString("N"));
    Equal(f.Raw.StockQuantity, 0); Equal(p.StockQuantity, 18); Equal(batch.WasteWeight, 2);
    Equal(batch.TotalCost, 3000); Equal(batch.Cuts.Sum(cut => cut.TotalCost), 3000);
    Equal(batch.PurchasePricePerKg, 300); Equal(batch.SourceProductId!.Value, f.Raw.Id);
    if (batch.SupplierName != f.Supplier.Name || batch.SourceInvoiceNumber != "RAW-001") throw new Exception("Source identity was not derived from the invoice");
    Equal(f.Supplier.TotalDebt, beforeDebt); Equal(await db.SupplierTransactions.CountAsync(), transactions);
    Equal(await db.Payments.CountAsync(), 0); Equal(await db.StockMovements.CountAsync(m => m.ReferenceType == "CarcassSource"), 1);
});
await Run("linked retry after source exhaustion returns original transfer and conflicts on a new weight", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var id = f.Invoice.Items.Single().Id;
    var key = Guid.NewGuid().ToString("N"); var service = new CarcassService(uow);
    var input = LinkedBatch(id, 10); var saved = await service.CreateBatchAsync(input, LinkedCuts(p, 8), key);
    Equal((await service.CreateBatchAsync(LinkedBatch(id, 10), LinkedCuts(p, 8), key)).Id, saved.Id);
    Equal((await service.CreateBatchAsync(input, LinkedCuts(p, 8), key)).Id, saved.Id);
    await Rejected(() => service.CreateBatchAsync(LinkedBatch(id, 9), LinkedCuts(p, 8), key));
    Equal(await db.CarcassBatches.CountAsync(), 1); Equal(await db.OperationReceipts.CountAsync(), 1);
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity, 0);
});
await Run("partial processing capacity is returned only by cancelling the linked batch", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var id = f.Invoice.Items.Single().Id; var service = new CarcassService(uow);
    var first = await service.CreateBatchAsync(LinkedBatch(id, 3), LinkedCuts(p, 2));
    await service.CreateBatchAsync(LinkedBatch(id, 2), LinkedCuts(p, 1));
    Equal((await service.GetSourceOptionsAsync()).Single().RemainingInvoiceQuantity, 5);
    await service.CancelBatchAsync(first.Id, "test");
    Equal((await service.GetSourceOptionsAsync()).Single().RemainingInvoiceQuantity, 8);
    Equal((await service.GetSourceOptionsAsync()).Single().AvailableStock, 8);
});
await Run("replenishing raw stock cannot process more than the selected invoice quantity", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var id = f.Invoice.Items.Single().Id; var service = new CarcassService(uow);
    await service.CreateBatchAsync(LinkedBatch(id, 8), LinkedCuts(p, 6));
    await new SupplierService(uow).CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = f.Supplier.Id },
        new[] { new PurchaseInvoiceLineInput { ProductId = f.Raw.Id, Quantity = 10m, UnitCost = 400m } });
    await Rejected(() => service.CreateBatchAsync(LinkedBatch(id, 5), LinkedCuts(p, 4)));
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity, 12);
    Equal(await db.CarcassBatches.CountAsync(), 1);
});
foreach (var invalid in new[] { "missing", "cancelled", "unit", "same-product", "insufficient-stock", "over-cut" })
await Run("linked processing rejects " + invalid + " without changing inventory", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var id = f.Invoice.Items.Single().Id;
    if (invalid == "cancelled") await new SupplierService(uow).CancelPurchaseInvoiceAsync(f.Invoice.Id, "test");
    if (invalid == "unit") { f.Invoice.Items.Single().Unit = "adet"; await db.SaveChangesAsync(); }
    if (invalid == "insufficient-stock") await new SaleService(uow).CreateSaleAsync(SaleFor(f.Raw, PaymentMethod.Kart, 8));
    var before = (await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity;
    await Rejected(() => new CarcassService(uow).CreateBatchAsync(LinkedBatch(invalid == "missing" ? 999999 : id, 5),
        LinkedCuts(invalid == "same-product" ? f.Raw : p, invalid == "over-cut" ? 6 : 4), Guid.NewGuid().ToString("N")));
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity, before);
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == p.Id)).StockQuantity, 10);
    Equal(await db.CarcassBatches.CountAsync(), 0); Equal(await db.OperationReceipts.CountAsync(), 0);
});
await Run("linked batch must be reversed before its invoice; full reversal restores raw stock and debt", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var service = new CarcassService(uow);
    var batch = await service.CreateBatchAsync(LinkedBatch(f.Invoice.Items.Single().Id, 10), LinkedCuts(p, 8));
    await Rejected(() => new SupplierService(uow).CancelPurchaseInvoiceAsync(f.Invoice.Id, "test"));
    Equal((await db.PurchaseInvoices.AsNoTracking().SingleAsync()).Status == PurchaseInvoiceStatus.Tamamlandi ? 1 : 0, 1);
    await service.CancelBatchAsync(batch.Id, "test");
    await Rejected(() => service.CancelBatchAsync(batch.Id, "test"));
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == p.Id)).StockQuantity, 10);
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity, 10);
    await new SupplierService(uow).CancelPurchaseInvoiceAsync(f.Invoice.Id, "test");
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity, 0);
    Equal((await db.Suppliers.AsNoTracking().SingleAsync()).TotalDebt, 0);
    Equal(await db.StockMovements.CountAsync(m => m.ReferenceType == "CarcassSourceCancel"), 1);
});
await Run("linked processing transfers current average cost and cancellation preserves later raw costs", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var supplierService = new SupplierService(uow);
    await supplierService.CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = f.Supplier.Id },
        new[] { new PurchaseInvoiceLineInput { ProductId = f.Raw.Id, Quantity = 5m, UnitCost = 600m } });
    var service = new CarcassService(uow);
    var batch = await service.CreateBatchAsync(LinkedBatch(f.Invoice.Items.Single().Id, 5), LinkedCuts(p, 4));
    Equal(batch.PurchasePricePerKg, 400); Equal(batch.TotalCost, 2000);
    await supplierService.CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = f.Supplier.Id },
        new[] { new PurchaseInvoiceLineInput { ProductId = f.Raw.Id, Quantity = 3m, UnitCost = 800m } });
    var expected = Math.Round((f.Raw.StockQuantity * f.Raw.PurchasePrice + 2000m) / (f.Raw.StockQuantity + 5m), 4);
    await service.CancelBatchAsync(batch.Id, "test"); Equal(f.Raw.StockQuantity, 18); Equal(f.Raw.PurchasePrice, expected);
});
foreach (var cancel in new[] { false, true })
await Run("linked " + (cancel ? "cancellation" : "creation") + " late audit failure rolls raw stock outputs and capacity back together", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var service = new CarcassService(uow); var id = f.Invoice.Items.Single().Id;
    CarcassBatch? saved = cancel ? await service.CreateBatchAsync(LinkedBatch(id, 5), LinkedCuts(p, 4)) : null;
    var rawBefore = f.Raw.StockQuantity; var outputBefore = p.StockQuantity;
    var batchCount = await db.CarcassBatches.CountAsync(); var movements = await db.StockMovements.CountAsync();
    await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailLinkedAudit BEFORE INSERT ON AuditLogs BEGIN SELECT RAISE(ABORT, 'injected linked audit failure'); END;");
    try
    {
        if (cancel) await service.CancelBatchAsync(saved!.Id, "test");
        else await service.CreateBatchAsync(LinkedBatch(id, 5), LinkedCuts(p, 4), Guid.NewGuid().ToString("N"));
        throw new Exception("Injected failure ignored");
    }
    catch (DbUpdateException) { }
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity, rawBefore);
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == p.Id)).StockQuantity, outputBefore);
    Equal(await db.CarcassBatches.CountAsync(), batchCount); Equal(await db.StockMovements.CountAsync(), movements);
    Equal((await service.GetSourceOptionsAsync()).Single().RemainingInvoiceQuantity, cancel ? 5 : 10);
});
await Run("concurrent processing cannot consume the same invoice capacity twice", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var id = f.Invoice.Items.Single().Id;
    var connection = db.Database.GetConnectionString();
    async Task<bool> Apply()
    {
        using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        using var unit = new UnitOfWork(context);
        await unit.Products.GetByIdAsync(f.Raw.Id);
        try { await new CarcassService(unit).CreateBatchAsync(LinkedBatch(id, 7), LinkedCuts(p, 5), Guid.NewGuid().ToString("N")); return true; }
        catch (InvalidOperationException) { return false; }
    }
    var results = await Task.WhenAll(Task.Run(Apply), Task.Run(Apply));
    Equal(results.Count(x => x), 1); Equal(await db.CarcassBatches.CountAsync(), 1);
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity, 3);
    Equal((await new CarcassService(uow).GetSourceOptionsAsync()).Single().RemainingInvoiceQuantity, 3);
});
await Run("legacy direct processing request hashes stay valid after adding invoice sources", async (db, uow, p, c) =>
{
    var batch = new CarcassBatch { CarcassType = "Dana", GrossWeight = 2, PurchasePricePerKg = 300, EntryDate = DateTime.Today };
    var cuts = LinkedCuts(p, 1); var key = Guid.NewGuid().ToString("N");
    var legacyHash = OperationRequest.Fingerprint(batch.BatchNumber, batch.EntryDate, batch.CarcassType,
        batch.SupplierName, batch.GrossWeight, batch.PurchasePricePerKg, batch.Notes,
        cuts.Select(cut => new object?[] { cut.ProductId, cut.Weight, cut.Notes }).ToArray());
    await new CarcassService(uow).CreateBatchAsync(batch, cuts, key);
    if ((await db.OperationReceipts.SingleAsync()).Fingerprint != legacyHash) throw new Exception("Legacy request hash changed");
});

await Run("linked reversal preserves soft-deleted source and output stock as inactive cards", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var service = new CarcassService(uow);
    var batch = await service.CreateBatchAsync(LinkedBatch(f.Invoice.Items.Single().Id, 10), LinkedCuts(p, 8));
    await new ProductService(uow).DeleteProductAsync(f.Raw.Id); await new ProductService(uow).DeleteProductAsync(p.Id);
    await service.CancelBatchAsync(batch.Id, "test");
    var cards = await db.Products.AsNoTracking().ToListAsync();
    Equal(cards.Single(x => x.Id == f.Raw.Id).StockQuantity, 10); Equal(cards.Single(x => x.Id == p.Id).StockQuantity, 10);
    if (cards.Any(x => x.IsDeleted || x.IsActive)) throw new Exception("Restored historical stock card must stay visible and inactive");
});
await Run("linked batch reversal with insufficient output stock does not restore phantom raw stock", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var service = new CarcassService(uow);
    var batch = await service.CreateBatchAsync(LinkedBatch(f.Invoice.Items.Single().Id, 10), LinkedCuts(p, 8));
    await new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart, 17));
    await Rejected(() => service.CancelBatchAsync(batch.Id, "test"));
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity, 0);
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == p.Id)).StockQuantity, 1);
    if ((await db.CarcassBatches.AsNoTracking().SingleAsync()).IsCancelled) throw new Exception("Failed reversal cancelled the batch");
    await Rejected(() => new SupplierService(uow).CancelPurchaseInvoiceAsync(f.Invoice.Id, "test"));
});
await Run("invoice cancellation racing processing yields exactly one valid outcome", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var line = f.Invoice.Items.Single().Id; var connection = db.Database.GetConnectionString();
    async Task<bool> Apply(bool process)
    {
        using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        using var unit = new UnitOfWork(context);
        try
        {
            if (process) await new CarcassService(unit).CreateBatchAsync(LinkedBatch(line, 7), LinkedCuts(p, 5));
            else await new SupplierService(unit).CancelPurchaseInvoiceAsync(f.Invoice.Id, "test");
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }
    var results = await Task.WhenAll(Task.Run(() => Apply(true)), Task.Run(() => Apply(false)));
    Equal(results.Count(x => x), 1);
    var cancelled = (await db.PurchaseInvoices.AsNoTracking().SingleAsync()).Status == PurchaseInvoiceStatus.IptalEdildi;
    Equal(await db.CarcassBatches.CountAsync(), cancelled ? 0 : 1);
    Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity, cancelled ? 0 : 3);
});
await Run("linked real form preserves its source through lost acknowledgement refresh and retry", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var fault = new FaultInternalWrite { LoseAcknowledgement = true };
            var form = new KasapPOS.WPF.ViewModels.CarcassViewModel(fault);
            if (!form.UseInvoiceSource) throw new Exception("New forms must default to the linked workflow");
            form.SelectedSource = form.Sources.Single(); form.GrossWeightText = "10"; form.Cuts.Single().WeightText = "8";
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var save = form.GetType().GetMethod("SaveAsync", flags)!;
            var refresh = form.GetType().GetMethod("LoadAsync", flags)!;
            var key = form.GetType().GetField("_requestId", flags)!; var initial = (string)key.GetValue(form)!;
            ((Task)save.Invoke(form, null)!).GetAwaiter().GetResult();
            ((Task)refresh.Invoke(form, new object?[] { null, true })!).GetAwaiter().GetResult();
            if (form.SelectedSource == null || (string)key.GetValue(form)! != initial) throw new Exception("Exhausted uncertain source was discarded");
            fault.LoseAcknowledgement = false;
            ((Task)save.Invoke(form, null)!).GetAwaiter().GetResult();
            Equal(form.Cuts.Count, 0); if (form.SelectedSource != null) throw new Exception("Completed source remained selected");
        });
        Equal(await db.CarcassBatches.CountAsync(), 1); Equal(await db.OperationReceipts.CountAsync(), 1);
        Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity, 0);
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});
await Run("linked form never silently falls back to direct stock when its source is missing", async (db, uow, p, c) =>
{
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var form = new KasapPOS.WPF.ViewModels.CarcassViewModel();
            form.GrossWeightText = "10"; form.Cuts.Single().WeightText = "8";
            var save = form.GetType().GetMethod("SaveAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            ((Task)save.Invoke(form, null)!).GetAwaiter().GetResult();
            Equal(form.Cuts.Count, 1);
        });
        Equal(await db.CarcassBatches.CountAsync(), 0); Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 10);
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});
await Run("old carcass schema upgrades twice without inventing invoice links or changing existing stock", async (db, uow, p, c) =>
{
    var batch = await new CarcassService(uow).CreateBatchAsync(new CarcassBatch
        { CarcassType = "Dana", SupplierName = "Old supplier", GrossWeight = 2, PurchasePricePerKg = 300 }, LinkedCuts(p, 1));
    await db.Database.OpenConnectionAsync();
    await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=OFF;");
    await db.Database.ExecuteSqlRawAsync("""
        CREATE TEMP TABLE OldBatchData AS SELECT Id, BatchNumber, EntryDate, CarcassType, SupplierName,
            GrossWeight, PurchasePricePerKg, TotalCost, Notes, IsCancelled, CancelledAt, CancelReason,
            CreatedAt, UpdatedAt, IsActive, IsDeleted FROM CarcassBatches;
        DROP TABLE CarcassBatches;
        CREATE TABLE CarcassBatches (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, BatchNumber TEXT NOT NULL,
            EntryDate TEXT NOT NULL, CarcassType TEXT NOT NULL, SupplierName TEXT NULL,
            GrossWeight TEXT NOT NULL, PurchasePricePerKg TEXT NOT NULL, TotalCost TEXT NOT NULL,
            Notes TEXT NULL, IsCancelled INTEGER NOT NULL, CancelledAt TEXT NULL, CancelReason TEXT NULL,
            CreatedAt TEXT NOT NULL, UpdatedAt TEXT NULL, IsActive INTEGER NOT NULL, IsDeleted INTEGER NOT NULL);
        INSERT INTO CarcassBatches SELECT * FROM OldBatchData;
        DROP TABLE OldBatchData;
        """);
    await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=ON;"); db.ChangeTracker.Clear();
    await DatabaseInitializer.InitializeAsync(db); await DatabaseInitializer.InitializeAsync(db);
    var old = await db.CarcassBatches.AsNoTracking().Include(b => b.Cuts).SingleAsync();
    if (old.PurchaseInvoiceItemId.HasValue || old.SourceProductId.HasValue || old.SourceInvoiceNumber != null)
        throw new Exception("An unverified invoice link was invented for an old batch");
    Equal(old.Id, batch.Id); Equal(old.Cuts.Count, 1); Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 11);
    await db.Database.CloseConnectionAsync();
});

await Run("linked add-cut action excludes the source product rather than proposing it as an output", async (db, uow, p, c) =>
{
    await LinkedFixture(db, uow, p); var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var form = new KasapPOS.WPF.ViewModels.CarcassViewModel(); form.SelectedSource = form.Sources.Single();
            form.Cuts.Clear(); form.AddCutCommand.Execute(null); form.AddCutCommand.Execute(null);
            Equal(form.Cuts.Count, 1); Equal(form.Cuts.Single().ProductId, p.Id);
        });
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});
await Run("linked form reports an already-cancelled uncertain request without claiming new stock", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var fault = new FaultInternalWrite { LoseAcknowledgement = true };
            var form = new KasapPOS.WPF.ViewModels.CarcassViewModel(fault);
            form.SelectedSource = form.Sources.Single(); form.GrossWeightText = "10"; form.Cuts.Single().WeightText = "8";
            var save = form.GetType().GetMethod("SaveAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            ((Task)save.Invoke(form, null)!).GetAwaiter().GetResult();
            using (var context = new AppDbContext())
            using (var unit = new UnitOfWork(context))
            {
                var service = new CarcassService(unit); var batch = service.GetBatchesAsync().GetAwaiter().GetResult().Single();
                service.CancelBatchAsync(batch.Id, "cancelled before retry").GetAwaiter().GetResult();
            }
            fault.LoseAcknowledgement = false; NotificationService.Items.Clear();
            ((Task)save.Invoke(form, null)!).GetAwaiter().GetResult();
            if (!NotificationService.Items.Any(message => message.Title == "Önceki İşlem İptal Edilmiş"))
                throw new Exception("Cancelled receipt was presented as newly added stock");
            Equal(form.Cuts.Count, 0);
        });
        Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity, 10);
        Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == p.Id)).StockQuantity, 10);
        Equal(await db.CarcassBatches.CountAsync(), 1);
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});

async Task<PurchaseInvoice> ReceiveLot(AppDbContext db, UnitOfWork uow, Product product,
    decimal quantity, string number, DateTime? expiry, DateTime? production = null)
{
    var supplier = await new SupplierService(uow).CreateSupplierAsync(new Supplier { Name = "Parti tedarikçisi " + number });
    return await new SupplierService(uow).CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = supplier.Id },
        new[] { new PurchaseInvoiceLineInput { ProductId = product.Id, Quantity = quantity, UnitCost = 300m,
            LotNumber = number, ExpiresOn = expiry, ProductionDate = production } });
}
async Task AssertLotBalance(AppDbContext db)
{
    var lots = await db.StockLots.AsNoTracking().ToListAsync();
    foreach (var product in await db.Products.AsNoTracking().ToListAsync())
        Equal(lots.Where(l => l.ProductId == product.Id).Sum(l => l.RemainingQuantity), product.StockQuantity);
    var entries = await db.StockLotEntries.AsNoTracking().ToListAsync();
    foreach (var lot in lots) Equal(entries.Where(e => e.StockLotId == lot.Id).Sum(e => e.Quantity), lot.RemainingQuantity);
}
await Run("lot opening preserves quantity with unknown dates and no invented shelf-life expiry", async (db, uow, p, c) =>
{
    var lot = await db.StockLots.SingleAsync(); Equal(lot.RemainingQuantity, 10);
    if (lot.ExpiresOn.HasValue || lot.ProductionDate.HasValue) throw new Exception("An opening date was invented");
    p.ShelfLifeDays = 3; await db.SaveChangesAsync();
    if ((await db.StockLots.SingleAsync()).ExpiresOn.HasValue) throw new Exception("Shelf life was applied to unknown stock");
    await AssertLotBalance(db);
});
await Run("FEFO consumes the closest known expiry before later and undated stock", async (db, uow, p, c) =>
{
    await ReceiveLot(db, uow, p, 2, "LATE", DateTime.Today.AddDays(5));
    await ReceiveLot(db, uow, p, 1, "EARLY", DateTime.Today.AddDays(1));
    var sale = await new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart, 2));
    var rows = await db.StockLotEntries.Include(e => e.StockLot).Where(e => e.Kind == "Sale").ToListAsync();
    Equal(-rows.Where(e => e.StockLot.LotNumber == "EARLY").Sum(e => e.Quantity), 1);
    Equal(-rows.Where(e => e.StockLot.LotNumber == "LATE").Sum(e => e.Quantity), 1);
    Equal(rows.Select(e => e.SaleItemId).Distinct().Single()!.Value, sale.Items.Single().Id);
    Equal((await db.StockLots.SingleAsync(l => l.SourceType == "Opening")).RemainingQuantity, 10);
    await AssertLotBalance(db);
});
await Run("expired stock is physical inventory but cannot produce a sale or payment", async (db, uow, p, c) =>
{
    await new ProductService(uow).UpdateStockAsync(p.Id, -10, "Cikis");
    await ReceiveLot(db, uow, p, 2, "EXPIRED", DateTime.Today.AddDays(-1));
    await Rejected(() => new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart)));
    Equal(await db.Sales.CountAsync(), 0); Equal(await db.Payments.CountAsync(), 0);
    Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 2);
    Equal((await new StockLotService(uow).GetSellableStockAsync()).GetValueOrDefault(p.Id), 0);
    await AssertLotBalance(db);
});
await Run("expiry date is inclusive and the next day closes the same remaining lot", async (db, uow, p, c) =>
{
    await new ProductService(uow).UpdateStockAsync(p.Id, -10, "Cikis");
    await ReceiveLot(db, uow, p, 2, "TODAY", DateTime.Today);
    var clock = new ReviewClock(DateTime.Today.AddHours(23)); var service = new SaleService(uow, clock);
    await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart)); clock.Set(DateTime.Today.AddDays(1));
    await Rejected(() => service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart)));
    Equal(await db.Sales.CountAsync(), 1); await AssertLotBalance(db);
});
await Run("partial customer returns retain source dates and stay held until an audited admin release", async (db, uow, p, c) =>
{
    await ReceiveLot(db, uow, p, 2, "RETURN-SOURCE", DateTime.Today.AddDays(3), DateTime.Today.AddDays(-1));
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart, 1));
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } });
    var returned = await db.StockLots.SingleAsync(l => l.SourceType == "CustomerReturn");
    Equal(returned.RemainingQuantity, 0.5m);
    if (!returned.IsOnHold || returned.ExpiresOn != DateTime.Today.AddDays(3) || !returned.ParentLotId.HasValue)
        throw new Exception("Return lost its source or was offered for immediate resale");
    var sellableBefore = (await new StockLotService(uow).GetSellableStockAsync())[p.Id];
    await new StockLotService(uow).SetHoldAsync(returned.Id, false, "Ürün ve etiket kontrol edildi");
    Equal((await new StockLotService(uow).GetSellableStockAsync())[p.Id], sellableBefore + 0.5m);
    Equal(await db.AuditLogs.CountAsync(l => l.ActionName == "Parti Kontrol Onayı"), 1);
    await AssertLotBalance(db);
});
await Run("cashier cannot release held stock and administrator cannot release expired stock", async (db, uow, p, c) =>
{
    await ReceiveLot(db, uow, p, 1, "OLD", DateTime.Today.AddDays(-1));
    var lot = await db.StockLots.SingleAsync(l => l.LotNumber == "OLD");
    await new StockLotService(uow).SetHoldAsync(lot.Id, true, "Ayrıldı");
    await Rejected(() => new StockLotService(uow).SetHoldAsync(lot.Id, false, "Kontrol"));
    UserContext.SignIn(new User { Username = "cashier", Role = UserRole.Kasiyer });
    try { await new StockLotService(uow).SetHoldAsync(lot.Id, false, "Kontrol"); throw new Exception("Cashier released a lot"); }
    catch (UnauthorizedAccessException) { }
    UserContext.SignOut(); await AssertLotBalance(db);
});
await Run("sale cancellation restores its exact allocation without creating customer-return hold stock", async (db, uow, p, c) =>
{
    await ReceiveLot(db, uow, p, 2, "CANCEL", DateTime.Today.AddDays(2));
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    await service.CancelSaleAsync(sale.Id);
    Equal((await db.StockLots.SingleAsync(l => l.LotNumber == "CANCEL")).RemainingQuantity, 2);
    Equal(await db.StockLots.CountAsync(l => l.SourceType == "CustomerReturn"), 0);
    await AssertLotBalance(db);
});
await Run("an invoice cannot be cancelled with replacement stock after its own lot was sold", async (db, uow, p, c) =>
{
    await new ProductService(uow).UpdateStockAsync(p.Id, -10, "Cikis");
    var original = await ReceiveLot(db, uow, p, 2, "SOLD-LOT", DateTime.Today.AddDays(1));
    await new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart, 2));
    await ReceiveLot(db, uow, p, 2, "OTHER-LOT", DateTime.Today.AddDays(5));
    await Rejected(() => new SupplierService(uow).CancelPurchaseInvoiceAsync(original.Id, "test"));
    Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 2);
    await AssertLotBalance(db);
});
await Run("linked processing consumes its own invoice lot and inherits the source expiry", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p);
    var sourceLot = await db.StockLots.SingleAsync(l => l.ProductId == f.Raw.Id);
    // Dates are supplied through a second real receipt; persisted dates are never edited.
    var known = await ReceiveLot(db, uow, f.Raw, 5, "RAW-KNOWN", DateTime.Today.AddDays(2), DateTime.Today.AddDays(-1));
    var batch = await new CarcassService(uow).CreateBatchAsync(LinkedBatch(known.Items.Single().Id, 5), LinkedCuts(p, 4));
    Equal((await db.StockLots.SingleAsync(l => l.LotNumber == "RAW-KNOWN")).RemainingQuantity, 0);
    Equal(sourceLot.RemainingQuantity, 10);
    var output = await db.StockLots.SingleAsync(l => l.SourceType == "CarcassBatch");
    if (output.ExpiresOn != DateTime.Today.AddDays(2) || batch.ExpiresOn != output.ExpiresOn) throw new Exception("Source expiry was not inherited");
    await AssertLotBalance(db);
});
await Run("processing cannot extend known source expiry and rolls both sides back", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p);
    var known = await ReceiveLot(db, uow, f.Raw, 5, "RAW-CAP", DateTime.Today.AddDays(2));
    var input = LinkedBatch(known.Items.Single().Id, 5); input.ExpiresOn = DateTime.Today.AddDays(3);
    await Rejected(() => new CarcassService(uow).CreateBatchAsync(input, LinkedCuts(p, 4)));
    Equal(await db.CarcassBatches.CountAsync(), 0); Equal((await db.Products.AsNoTracking().SingleAsync(x => x.Id == f.Raw.Id)).StockQuantity, 15);
    await AssertLotBalance(db);
});
await Run("processing cannot use an expired source even while another raw lot is available", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var known = await ReceiveLot(db, uow, f.Raw, 5, "RAW-OLD", DateTime.Today.AddDays(-1));
    await Rejected(() => new CarcassService(uow).CreateBatchAsync(LinkedBatch(known.Items.Single().Id, 5), LinkedCuts(p, 4)));
    Equal(await db.CarcassBatches.CountAsync(), 0); await AssertLotBalance(db);
});
await Run("processing cancellation restores the exact source lot and removes its output lot", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var service = new CarcassService(uow);
    var input = LinkedBatch(f.Invoice.Items.Single().Id, 5); var batch = await service.CreateBatchAsync(input, LinkedCuts(p, 4));
    await service.CancelBatchAsync(batch.Id, "test");
    Equal((await db.StockLots.SingleAsync(l => l.ProductId == f.Raw.Id)).RemainingQuantity, 10);
    Equal((await db.StockLots.SingleAsync(l => l.SourceType == "CarcassBatch")).RemainingQuantity, 0);
    await AssertLotBalance(db);
});
await Run("multiple quick stock lines for one product retain distinct lot identities", async (db, uow, p, c) =>
{
    await new StockService(uow).ReceiveStockAsync(new[] {
        new StockEntryLine { ProductId = p.Id, Quantity = 1, UnitCost = 300, LotNumber = "QUICK-A", ExpiresOn = DateTime.Today.AddDays(1) },
        new StockEntryLine { ProductId = p.Id, Quantity = 2, UnitCost = 300, LotNumber = "QUICK-B", ExpiresOn = DateTime.Today.AddDays(2) }
    }, "Q", null);
    Equal((await db.StockLots.SingleAsync(l => l.LotNumber == "QUICK-A")).RemainingQuantity, 1);
    Equal((await db.StockLots.SingleAsync(l => l.LotNumber == "QUICK-B")).RemainingQuantity, 2);
    await AssertLotBalance(db);
});
await Run("invalid lot date order rejects the entire invoice including supplier debt", async (db, uow, p, c) =>
{
    await Rejected(() => ReceiveLot(db, uow, p, 1, "BAD-DATES", DateTime.Today.AddDays(-1), DateTime.Today));
    Equal(await db.PurchaseInvoices.CountAsync(), 0); Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 10);
    Equal((await db.Suppliers.AsNoTracking().SingleAsync()).TotalDebt, 0); await AssertLotBalance(db);
});
await Run("lot metadata participates in retry conflicts without changing legacy empty-metadata hashes", async (db, uow, p, c) =>
{
    var supplier = await new SupplierService(uow).CreateSupplierAsync(new Supplier { Name = "Lot retry" });
    var key = Guid.NewGuid().ToString("N"); var lines = new[] { new PurchaseInvoiceLineInput { ProductId = p.Id, Quantity = 1, UnitCost = 300, LotNumber = "RETRY", ExpiresOn = DateTime.Today.AddDays(2) } };
    PurchaseInvoice Input() => new() { SupplierId = supplier.Id, InvoiceDate = DateTime.Today };
    var service = new SupplierService(uow); await service.CreatePurchaseInvoiceAsync(Input(), lines, requestId: key);
    await service.CreatePurchaseInvoiceAsync(Input(), lines, requestId: key);
    lines[0].ExpiresOn = DateTime.Today.AddDays(3);
    await Rejected(() => service.CreatePurchaseInvoiceAsync(Input(), lines, requestId: key));
    Equal(await db.StockLots.CountAsync(l => l.LotNumber == "RETRY"), 1); await AssertLotBalance(db);
});
await Run("saved lot history and source dates cannot be edited or quantities changed outside stock movements", async (db, uow, p, c) =>
{
    var entry = await db.StockLotEntries.SingleAsync(); entry.Quantity = 99; await Rejected(() => db.SaveChangesAsync()); db.ChangeTracker.Clear();
    var lot = await db.StockLots.SingleAsync(); lot.ExpiresOn = DateTime.Today; await Rejected(() => db.SaveChangesAsync()); db.ChangeTracker.Clear();
    lot = await db.StockLots.SingleAsync(); lot.RemainingQuantity = 1; await Rejected(() => db.SaveChangesAsync()); db.ChangeTracker.Clear();
    await AssertLotBalance(db);
});
await Run("late sale audit failure rolls lot allocations stock money and receipt back together", async (db, uow, p, c) =>
{
    var initial = await db.StockLotEntries.CountAsync();
    await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER RejectLotAudit BEFORE INSERT ON AuditLogs BEGIN SELECT RAISE(ABORT, 'lot audit failure'); END;");
    try { await new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart)); throw new Exception("Failure ignored"); } catch (DbUpdateException) { }
    Equal(await db.Sales.CountAsync(), 0); Equal(await db.Payments.CountAsync(), 0); Equal(await db.StockLotEntries.CountAsync(), initial);
    await AssertLotBalance(db);
});
await Run("concurrent sales cannot allocate the same remaining lot twice", async (db, uow, p, c) =>
{
    var connection = db.Database.GetConnectionString();
    async Task<bool> Apply()
    {
        using var other = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        using var unit = new UnitOfWork(other); await unit.Products.GetByIdAsync(p.Id);
        try { await new SaleService(unit).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart, 7)); return true; }
        catch (InvalidOperationException) { return false; }
    }
    var results = await Task.WhenAll(Task.Run(Apply), Task.Run(Apply)); Equal(results.Count(x => x), 1);
    Equal((await db.StockLots.AsNoTracking().SingleAsync()).RemainingQuantity, 3); await AssertLotBalance(db);
});
await Run("direct SQL stock drift is detected instead of fabricating a new known lot", async (db, uow, p, c) =>
{
    await db.Database.ExecuteSqlRawAsync("UPDATE Products SET StockQuantity = '20.0';");
    await Rejected(() => new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart)));
    Equal(await db.StockLots.CountAsync(), 1); Equal(await db.Sales.CountAsync(), 0);
});

await Run("old stock migrates once to anonymous dated-unknown lots and old returns remain unverified", async (db, uow, p, c) =>
{
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart));
    await db.Database.ExecuteSqlRawAsync("DROP TABLE StockLotEntries; DROP TABLE StockLots;"); db.ChangeTracker.Clear();
    await DatabaseInitializer.InitializeAsync(db); await DatabaseInitializer.InitializeAsync(db);
    var baseline = await db.StockLots.SingleAsync(); Equal(baseline.RemainingQuantity, 9);
    if (baseline.SourceType != "LegacyOpening" || baseline.ExpiresOn.HasValue || baseline.ProductionDate.HasValue)
        throw new Exception("Historical stock provenance was fabricated");
    await service.RefundSaleAsync(sale.Id);
    var returned = await db.StockLots.SingleAsync(l => l.SourceType == "LegacyRecovery");
    if (!returned.IsOnHold || returned.ParentLotId.HasValue || returned.ExpiresOn.HasValue)
        throw new Exception("Old refund received a guessed source or expiry");
    await AssertLotBalance(db);
});
await Run("explicit disposal removes only the selected lot including held expired stock", async (db, uow, p, c) =>
{
    await ReceiveLot(db, uow, p, 2, "DISPOSE-OLD", DateTime.Today.AddDays(-1));
    await ReceiveLot(db, uow, p, 3, "KEEP", DateTime.Today.AddDays(5));
    var lot = await db.StockLots.SingleAsync(l => l.LotNumber == "DISPOSE-OLD");
    await new StockLotService(uow).SetHoldAsync(lot.Id, true, "Ayrıldı");
    await new StockLotService(uow).DisposeAsync(lot.Id, 1.5m, "STT geçmiş ürün ayrıldı");
    Equal(lot.RemainingQuantity, 0.5m); Equal((await db.StockLots.SingleAsync(l => l.LotNumber == "KEEP")).RemainingQuantity, 3);
    await Rejected(() => new StockLotService(uow).DisposeAsync(lot.Id, 1m, "Fazla")); await AssertLotBalance(db);
});
await Run("late disposal audit failure restores both physical stock and the selected lot", async (db, uow, p, c) =>
{
    var lot = await db.StockLots.SingleAsync();
    await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER RejectDisposal BEFORE INSERT ON AuditLogs BEGIN SELECT RAISE(ABORT, 'disposal failure'); END;");
    try { await new StockLotService(uow).DisposeAsync(lot.Id, 1, "test"); throw new Exception("Failure ignored"); } catch (DbUpdateException) { }
    Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 10); await AssertLotBalance(db);
});
await Run("lot ledger insertion failure rolls stock and sale back rather than leaving an unallocated sale", async (db, uow, p, c) =>
{
    await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER RejectLotEntry BEFORE INSERT ON StockLotEntries BEGIN SELECT RAISE(ABORT, 'entry failure'); END;");
    try { await new SaleService(uow).CreateSaleAsync(SaleFor(p, PaymentMethod.Kart)); throw new Exception("Failure ignored"); } catch (DbUpdateException) { }
    Equal(await db.Sales.CountAsync(), 0); Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 10); await AssertLotBalance(db);
});
await Run("linked inherited expiry preserves idempotency for both the blank original request and saved document", async (db, uow, p, c) =>
{
    var f = await LinkedFixture(db, uow, p); var receipt = await ReceiveLot(db, uow, f.Raw, 5, "KEY-DATE", DateTime.Today.AddDays(2));
    var id = receipt.Items.Single().Id; var key = Guid.NewGuid().ToString("N"); var service = new CarcassService(uow);
    var input = LinkedBatch(id, 5); var result = await service.CreateBatchAsync(input, LinkedCuts(p, 4), key);
    Equal((await service.CreateBatchAsync(LinkedBatch(id, 5), LinkedCuts(p, 4), key)).Id, result.Id);
    Equal((await service.CreateBatchAsync(input, LinkedCuts(p, 4), key)).Id, result.Id);
    Equal(await db.CarcassBatches.CountAsync(), 1); await AssertLotBalance(db);
});
await Run("cashier product cards show sellable stock rather than held or expired physical stock", async (db, uow, p, c) =>
{
    await new ProductService(uow).UpdateStockAsync(p.Id, -10, "Cikis");
    await ReceiveLot(db, uow, p, 2, "UI-OLD", DateTime.Today.AddDays(-1));
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var form = new KasapPOS.WPF.ViewModels.SaleViewModel(); form.Initialization.GetAwaiter().GetResult();
            Equal(form.Products.Single().StockQuantity, 0); Equal(form.Products.Single().PhysicalStockQuantity, 2);
            if (form.Products.Single().StatusText != "Satışa kapalı") throw new Exception("Expired stock was offered as available");
        });
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});

await Run("lot disposal retries write only one decrease and reject a changed quantity", async (db, uow, p, c) =>
{
    var lot = await db.StockLots.SingleAsync(); var key = Guid.NewGuid().ToString("N"); var service = new StockLotService(uow);
    await service.DisposeAsync(lot.Id, 10, "Fire kontrolü", key); await service.DisposeAsync(lot.Id, 10, "Fire kontrolü", key);
    await Rejected(() => service.DisposeAsync(lot.Id, 1, "Fire kontrolü", key));
    Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 0); Equal(await db.OperationReceipts.CountAsync(), 1);
    await AssertLotBalance(db);
});
await Run("a lot or ledger entry cannot be injected outside the stock transaction pipeline", async (db, uow, p, c) =>
{
    var lot = await db.StockLots.SingleAsync();
    db.StockLotEntries.Add(new StockLotEntry { StockLotId = lot.Id, Quantity = 5, Kind = "forged", OccurredAt = DateTime.Now });
    await Rejected(() => db.SaveChangesAsync()); db.ChangeTracker.Clear();
    db.StockLots.Add(new StockLot { ProductId = p.Id, LotNumber = "forged", RemainingQuantity = 5, ReceivedQuantity = 5, SourceType = "forged" });
    await Rejected(() => db.SaveChangesAsync()); db.ChangeTracker.Clear(); await AssertLotBalance(db);
});
await Run("lot disposal real form retains its request after lost acknowledgement and ignores a second click", async (db, uow, p, c) =>
{
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var fault = new FaultLotDisposal { Gate = new TaskCompletionSource(), LoseAcknowledgement = true };
            var form = new KasapPOS.WPF.ViewModels.StockLotViewModel(fault); form.SelectedLot = form.Lots.Single();
            form.ReasonText = "Stok sayımı sonrası fire"; form.DisposalQuantityText = "2";
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var save = form.GetType().GetMethod("DisposeAsync", flags)!; var key = form.GetType().GetField("_disposalRequestId", flags)!;
            var originalKey = (string)key.GetValue(form)!;
            var first = (Task)save.Invoke(form, null)!; ((Task)save.Invoke(form, null)!).GetAwaiter().GetResult(); Equal(fault.Calls, 1);
            fault.Gate.SetResult(); first.GetAwaiter().GetResult();
            if ((string)key.GetValue(form)! != originalKey || form.DisposalQuantityText != "2") throw new Exception("Uncertain disposal was cleared");
            fault.Gate = null; fault.LoseAcknowledgement = false; ((Task)save.Invoke(form, null)!).GetAwaiter().GetResult();
            if (form.DisposalQuantityText != "" || (string)key.GetValue(form)! == originalKey) throw new Exception("Confirmed disposal was not cleared");
        });
        Equal((await db.Products.AsNoTracking().SingleAsync()).StockQuantity, 8); Equal(await db.OperationReceipts.CountAsync(), 1); await AssertLotBalance(db);
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});

await Run("a partial return spanning several sold lots never guesses its physical source or expiry", async (db, uow, p, c) =>
{
    await ReceiveLot(db, uow, p, 1, "MULTI-A", DateTime.Today.AddDays(1));
    await ReceiveLot(db, uow, p, 1, "MULTI-B", DateTime.Today.AddDays(2));
    var service = new SaleService(uow); var sale = await service.CreateSaleAsync(SaleFor(p, PaymentMethod.Kart, 2));
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 0.5m } });
    await service.RefundItemsAsync(sale.Id, new[] { new SaleRefundLineInput { SaleItemId = sale.Items.Single().Id, Quantity = 1.5m } });
    var returns = await db.StockLots.Where(l => l.SourceType == "UnverifiedReturn").ToListAsync();
    Equal(returns.Sum(l => l.RemainingQuantity), 2);
    if (returns.Count != 2 || returns.Any(l => !l.IsOnHold || l.ParentLotId.HasValue || l.ExpiresOn.HasValue || l.ProductionDate.HasValue))
        throw new Exception("An ambiguous physical return received a guessed source/date");
    await AssertLotBalance(db);
});

await Run("invalid typed expiry text cannot silently become an unknown date in the purchase form", async (db, uow, p, c) =>
{
    await new SupplierService(uow).CreateSupplierAsync(new Supplier { Name = "Date validation" });
    var oldPath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource);
        OnSta(() =>
        {
            var form = new KasapPOS.WPF.ViewModels.PurchaseInvoiceViewModel();
            form.Lines.Single().ExpiresOnText = "31.02.2026";
            var save = form.GetType().GetMethod("SaveAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            ((Task)save.Invoke(form, null)!).GetAwaiter().GetResult();
            Equal(form.Lines.Count, 1);
        });
        Equal(await db.PurchaseInvoices.CountAsync(), 0);
    }
    finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", oldPath); }
});

await Run("label expiry comes only from the selected lot and never from product shelf life", async (db, uow, p, c) =>
{
    p.ShelfLifeDays = 100;
    var lot = new StockLot { Id = 123, ProductId = p.Id, RemainingQuantity = 2 };
    await Rejected(() => { LabelStockRules.Validate(p, lot, 1, 1, DateTime.Today); return Task.CompletedTask; });
    lot.ExpiresOn = DateTime.Today.AddDays(2);
    if (LabelStockRules.Validate(p, lot, 1, 1, DateTime.Today) != DateTime.Today.AddDays(2)) throw new Exception("Shelf life replaced the lot expiry");
    await Rejected(() => { LabelStockRules.Validate(p, lot, 1, 3, DateTime.Today); return Task.CompletedTask; });
    lot.IsOnHold = true; await Rejected(() => { LabelStockRules.Validate(p, lot, 1, 1, DateTime.Today); return Task.CompletedTask; });
    lot.IsOnHold = false; lot.ExpiresOn = DateTime.Today.AddDays(-1);
    await Rejected(() => { LabelStockRules.Validate(p, lot, 1, 1, DateTime.Today); return Task.CompletedTask; });
});
await Run("label print document rejects missing lot or unknown and expired dates before opening a printer", async (db, uow, p, c) =>
{
    await Rejected(() => { LabelPrintService.BuildDocument(new LabelData { StockLotId = 1 }, 1, new LabelPrintSettings()); return Task.CompletedTask; });
    await Rejected(() => { LabelPrintService.BuildDocument(new LabelData { StockLotId = 1, ExpiryDate = DateTime.Today.AddDays(-1) }, 1, new LabelPrintSettings()); return Task.CompletedTask; });
    await Rejected(() => { LabelPrintService.BuildDocument(new LabelData { ExpiryDate = DateTime.Today.AddDays(1) }, 1, new LabelPrintSettings()); return Task.CompletedTask; });
});
await Run("label preview keeps unknown expiry explicit and a known lot document can be prepared without printing", async (db, uow, p, c) =>
{
    OnSta(() =>
    {
        var data = new LabelData { ProductName = "Deneme", Barcode = "1234567890128", Quantity = 1, UnitPrice = 600, TotalPrice = 600 };
        var view = (System.Windows.Controls.Viewbox)LabelVisualBuilder.Build(data);
        var canvas = (System.Windows.Controls.Canvas)view.Child;
        if (!canvas.Children.OfType<System.Windows.Controls.TextBlock>().Any(text => text.Text == "Son Tüketim: Bilinmiyor"))
            throw new Exception("Unknown expiry was printed as today's date");
        data.StockLotId = 123; data.ExpiryDate = DateTime.Today.AddDays(2);
        Equal(LabelPrintService.BuildDocument(data, 2, new LabelPrintSettings()).Pages.Count, 2);
    });
    await Task.CompletedTask;
});

await Run("zero-cost quick receipts preserve stock value and reject excess cost precision", async (db, uow, p, c) =>
{
    await new StockService(uow).ReceiveStockAsync(new[] { new StockEntryLine { ProductId = p.Id, Quantity = 2, UnitCost = 0 } }, "FREE", null);
    Equal(p.StockQuantity, 12); Equal(p.PurchasePrice, 333.3333m);
    await Rejected(() => new StockService(uow).ReceiveStockAsync(new[] { new StockEntryLine { ProductId = p.Id, Quantity = 1, UnitCost = 0.00001m } }, "PRECISION", null));
    await AssertLotBalance(db);
});
await DraftAcceptance.Run(Run, OnSta, dataRoot);
Console.WriteLine($"RESULT | passed={passed} failed={failed}");
Console.WriteLine("TEST DATA ONLY | " + dataRoot);
Environment.ExitCode = failed == 0 ? 0 : 1;

sealed class ReviewClock(DateTime value) : TimeProvider
{
    private DateTime _value = value;
    public void Set(DateTime value) => _value = value;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(_value, DateTimeKind.Utc));
}

sealed class FaultCheckout : SaleCheckoutOperations
{
    public string Fault { get; set; } = "none";
    public TaskCompletionSource? Gate { get; set; }
    public int SaveCalls { get; private set; }
    public override async Task<Sale> SaveAsync(Sale sale)
    {
        SaveCalls++; if (Gate != null) await Gate.Task;
        var saved = await base.SaveAsync(sale);
        if (Fault is "ack" or "uncertain") throw new IOException("Injected lost commit acknowledgement");
        return saved;
    }
    public override Task<Sale?> FindAsync(string requestId) => Fault == "uncertain"
        ? Task.FromException<Sale?>(new IOException("Injected lookup failure")) : base.FindAsync(requestId);
    public override async Task<bool> ReadAutoPrintAsync()
    {
        if (Fault == "settings") throw new IOException("Injected settings read failure");
        if (Fault == "refresh")
        {
            using var db = new AppDbContext(); await db.Database.ExecuteSqlRawAsync("ALTER TABLE Products DROP COLUMN Description;");
        }
        return Fault == "printer";
    }
    public override Task PrintAsync(int saleId, bool showDialog) => Task.FromException(new IOException("Injected printer failure"));
}

sealed class FaultInternalWrite : InternalWriteOperations
{
    public override async Task<StockEntryResult> ReceiveStockAsync(IEnumerable<StockEntryLine> lines, string? invoice, string? notes, int? userId, string key)
    { await Before(); var result = await base.ReceiveStockAsync(lines, invoice, notes, userId, key); After(); return result; }
    public bool LoseAcknowledgement { get; set; }
    public TaskCompletionSource? Gate { get; set; }
    public int Calls { get; private set; }
    private async Task Before() { Calls++; if (Gate != null) await Gate.Task; }
    private void After() { if (LoseAcknowledgement) throw new IOException("Injected lost write acknowledgement"); }
    public override async Task CollectAsync(int id, decimal amount, PaymentMethod method, string key)
    { await Before(); await base.CollectAsync(id, amount, method, key); After(); }
    public override async Task PayCreditAsync(int id, decimal amount, PaymentMethod method, string key)
    { await Before(); await base.PayCreditAsync(id, amount, method, key); After(); }
    public override async Task PaySupplierAsync(int id, decimal amount, PaymentMethod method, string key)
    { await Before(); await base.PaySupplierAsync(id, amount, method, key); After(); }
    public override async Task<PurchaseInvoice> SaveInvoiceAsync(PurchaseInvoice invoice, IEnumerable<PurchaseInvoiceLineInput> lines, int? userId, string key)
    { await Before(); var result = await base.SaveInvoiceAsync(invoice, lines, userId, key); After(); return result; }
    public override async Task<CarcassBatch> SaveBatchAsync(CarcassBatch batch, IEnumerable<CarcassCutInput> cuts, string key)
    { await Before(); var result = await base.SaveBatchAsync(batch, cuts, key); After(); return result; }
}

sealed class FaultLotDisposal : InternalWriteOperations
{
    public bool LoseAcknowledgement { get; set; }
    public TaskCompletionSource? Gate { get; set; }
    public int Calls { get; private set; }
    public override async Task DisposeLotAsync(int lotId, decimal quantity, string reason, string requestId)
    {
        Calls++; if (Gate != null) await Gate.Task;
        await base.DisposeLotAsync(lotId, quantity, reason, requestId);
        if (LoseAcknowledgement) throw new IOException("Injected lost disposal acknowledgement");
    }
}
