using KasapPOS.Core;
using System.IO;
using KasapPOS.Data;
using KasapPOS.Services;
using Microsoft.EntityFrameworkCore;
using KasapPOS.WPF.Services;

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
await Run("D01 barcode ambiguity must not silently pick the wrong product", (db,uow,p,c) => {
    p.PLUCode="12345"; p.StockQuantity=100m; db.SaveChanges();
    var other=new Product {Name="Other item",CategoryId=p.CategoryId,PLUCode="123450",ProductCode="other",Barcode="1234567890135",SalesPrice=900m,StockQuantity=100m};
    db.Products.Add(other); db.SaveChanges();
    var label=new BarcodeService("2","{PLU:5}{WEIGHT:5}{FILLER:1}","g").GenerateVariableWeightBarcode("12345",1.25m,750m);
    var oldPath=Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH",db.Database.GetDbConnection().DataSource);
        OnSta(()=> {
            var vm=new KasapPOS.WPF.ViewModels.SaleViewModel {BarcodeInput=label};
            var method=typeof(KasapPOS.WPF.ViewModels.SaleViewModel).GetMethod("AddByBarcodeAsync",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
            ((Task)method.Invoke(vm,null)!).GetAwaiter().GetResult();
            Console.WriteLine($"OBSERVE D01 | expected product={p.Id}, kg=1.25; actual product={vm.Cart.Single().ProductId}, kg={vm.Cart.Single().Quantity}");
            Equal(vm.Cart.Single().ProductId,p.Id); Equal(vm.Cart.Single().Quantity,1.25m);
        });
    } finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH",oldPath); }
    return Task.CompletedTask;
});
await Run("D02 sold product deletion must not block a legitimate refund", async(db,uow,p,c)=> {
    var service=new SaleService(uow); var sale=await service.CreateSaleAsync(SaleFor(p,PaymentMethod.Nakit,paid:600));
    await new ProductService(uow).DeleteProductAsync(p.Id);
    await service.RefundSaleAsync(sale.Id);
    Equal((await db.Products.IgnoreQueryFilters().SingleAsync()).StockQuantity,10);
});
await Run("D03 unit product must reject fractional refund", async(db,uow,p,c)=> {
    p.Unit=ProductUnit.Adet; await db.SaveChangesAsync();
    var service=new SaleService(uow); var sale=await service.CreateSaleAsync(SaleFor(p,PaymentMethod.Kart));
    await Rejected(()=>service.RefundItemsAsync(sale.Id,new[]{new SaleRefundLineInput {SaleItemId=sale.Items.Single().Id,Quantity=0.5m}}));
});
await Run("D04 unit product must reject fractional stock receipts", async(db,uow,p,c)=> {
    p.Unit=ProductUnit.Adet; await db.SaveChangesAsync();
    await Rejected(()=>new StockService(uow).ReceiveStockAsync(new[]{new StockEntryLine {ProductId=p.Id,Quantity=0.5m,UnitCost=400m}},"audit",null));
});
await Run("D05 debt balance must match ledger after sub-cent input", async(db,uow,p,c)=> {
    await new CustomerService(uow).AddDebtAsync(c.Id,0.001m);
    Equal(c.TotalDebt,(await db.CustomerTransactions.ToListAsync()).Sum(x=>x.Amount));
});
await Run("D06 payment must reject sub-cent collections", async(db,uow,p,c)=> {
    var service=new CustomerService(uow); await service.AddDebtAsync(c.Id,600m);
    await Rejected(()=>service.RecordPaymentAsync(c.Id,0.001m));
});
await Run("D07 product unit change must preserve the existing stock unit", async(db,uow,p,c)=> {
    var replacement=new Product {Id=p.Id,Name=p.Name,CategoryId=p.CategoryId,Barcode=p.Barcode,ProductCode=p.ProductCode,StockQuantity=p.StockQuantity,SalesPrice=p.SalesPrice,PurchasePrice=p.PurchasePrice,Unit=ProductUnit.Adet};
    await Rejected(()=>new ProductService(uow).UpdateProductAsync(replacement));
});
await Run("D08 cashier cannot write administrator finance records", async(db,uow,p,c)=> {
    UserContext.SignIn(new User {Username="audit-cashier",Role=UserRole.Kasiyer});
    try {
        try { await new FinanceService(uow).AddTransactionAsync(new FinanceTransaction {Category="audit",Amount=50m,Type=FinanceTransactionType.Gider,AccountType=FinanceAccountType.Kasa}); }
        catch(UnauthorizedAccessException) {return;}
        throw new Exception("Cashier finance mutation accepted by service");
    } finally {UserContext.SignOut();}
});
await Run("D09 partial-refund report must reconcile headline and top-product revenue", async(db,uow,p,c)=> {
    var service=new SaleService(uow); var sale=await service.CreateSaleAsync(SaleFor(p,PaymentMethod.Kart));
    await service.RefundItemsAsync(sale.Id,new[]{new SaleRefundLineInput {SaleItemId=sale.Items.Single().Id,Quantity=0.5m}});
    var oldPath=Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
    try {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH",db.Database.GetDbConnection().DataSource);
        OnSta(()=> {
            var vm=new KasapPOS.WPF.ViewModels.DashboardViewModel();
            var method=typeof(KasapPOS.WPF.ViewModels.DashboardViewModel).GetMethod("LoadDataAsync",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
            ((Task)method.Invoke(vm,null)!).GetAwaiter().GetResult();
            Console.WriteLine($"OBSERVE D09 | headline={vm.PeriodRevenue}, top-product={vm.TopProducts.Sum(x=>x.Revenue)}");
            Equal(vm.TopProducts.Sum(x=>x.Revenue),vm.PeriodRevenue);
        });
    } finally {Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH",oldPath);}
});
await Run("D10 later refund must not silently erase an earlier day's sales", async(db,uow,p,c)=> {
    p.VatRate=0; await db.SaveChangesAsync();
    var service=new SaleService(uow); var sale=await service.CreateSaleAsync(SaleFor(p,PaymentMethod.Kart));
    sale.SaleDate=DateTime.Today.AddDays(-1).AddHours(12); await db.SaveChangesAsync();
    await service.RefundSaleAsync(sale.Id);
    var yesterday=await new FinanceService(uow).GetSummaryAsync(DateTime.Today.AddDays(-1),DateTime.Today.AddDays(-1));
    Console.WriteLine($"OBSERVE D10 | yesterday after today's refund: {yesterday.PeriodNetSales}");
    Equal(yesterday.PeriodNetSales,600);
});
await Run("D11 a customer cash sale with change must not create debt on refund", async(db,uow,p,c)=> {
    var service=new SaleService(uow); var sale=await service.CreateSaleAsync(SaleFor(p,PaymentMethod.Nakit,customerId:c.Id,paid:800m));
    await service.RefundSaleAsync(sale.Id); Equal(c.TotalDebt,0);
});
await Run("D12 closed-session finance records cannot be silently deleted", async(db,uow,p,c)=> {
    var register=new CashRegisterService(uow); await register.OpenAsync(100m);
    var finance=new FinanceService(uow);
    var income=await finance.AddTransactionAsync(new FinanceTransaction {Category="audit",Amount=50m,Type=FinanceTransactionType.Gelir,AccountType=FinanceAccountType.Kasa});
    var closed=await register.CloseAsync(150m);
    await Rejected(()=>finance.DeleteTransactionAsync(income.Id));
});
await Run("D13 actual backup can restore to a separate database", async(db,uow,p,c)=> {
    var source=db.Database.GetDbConnection().DataSource;
    var backupService=new BackupService(source,Path.Combine(dataRoot,"restore-backups"));
    var backup=await backupService.CreateBackupAsync(BackupKind.Manuel);
    var destination=Path.Combine(dataRoot,Guid.NewGuid()+"-restored.db");
    var restore=new BackupService(destination);
    await restore.RestoreAsync(backup.FilePath,false);
    using var restored=new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source="+destination).Options);
    Equal(await restored.Products.CountAsync(),1); Equal((await restored.Products.SingleAsync()).StockQuantity,10);
});
await Run("D14 backup validation must reject tables with incompatible column structure", async(db,uow,p,c)=> {
    var fake=Path.Combine(dataRoot,Guid.NewGuid()+"-wrong-schema.db");
    await using(var conn=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+fake)) {
        await conn.OpenAsync();
        foreach(var table in new[]{"Products","Sales","SaleItems","Users","AppSettings"}) {
            using var cmd=conn.CreateCommand(); cmd.CommandText=$"CREATE TABLE {table} (Id INTEGER);"; await cmd.ExecuteNonQueryAsync();
        }
    }
    var result=await new BackupService(fake).VerifyAsync(fake);
    if(result.IsValid) throw new Exception("Wrong-schema database was accepted as a valid backup");
});
await Run("D15 fresh database initialization is repeatable", async(db,uow,p,c)=> {
    await DatabaseInitializer.InitializeAsync(db); await DatabaseInitializer.InitializeAsync(db);
    Equal(await db.Products.CountAsync(),1);
});
await Run("D16 partial credit refund preserves customer credit after later collection", async(db,uow,p,c)=> {
    var service=new SaleService(uow); var sale=await service.CreateSaleAsync(SaleFor(p,PaymentMethod.Veresiye,customerId:c.Id));
    await new CustomerService(uow).RecordPaymentAsync(c.Id,600m);
    await service.RefundItemsAsync(sale.Id,new[]{new SaleRefundLineInput {SaleItemId=sale.Items.Single().Id,Quantity=0.5m}});
    Equal(c.TotalDebt,-300m);
});
Console.WriteLine("OBSERVE D17 | price-only label 600 / current 800 => quantity="+KasapPOS.WPF.Helpers.ScaleSaleCalculator.Resolve(null,600m,800m,1m).Quantity);
Console.WriteLine($"RESULT | passed={passed} failed={failed}");
Console.WriteLine("TEST DATA ONLY | " + dataRoot);
Environment.ExitCode = failed == 0 ? 0 : 1;
