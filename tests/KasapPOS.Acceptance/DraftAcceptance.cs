using System.Reflection;
using System.IO;
using System.Text.Json;
using KasapPOS.Core;
using KasapPOS.Data;
using KasapPOS.Services;
using KasapPOS.WPF.Services;
using KasapPOS.WPF.ViewModels;
using Microsoft.EntityFrameworkCore;

internal static class DraftAcceptance
{
    public static void Child(string path, Action<Action> sta)
    {
        Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", path);
        sta(() => { var form = new StockEntryViewModel(); form.Initialization.GetAwaiter().GetResult(); form.NotesText = "separate-process-draft"; form.Lines.Single().QuantityText = "3,125"; });
    }
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static void Invoke(object form, string method) => ((Task)form.GetType().GetMethod(method, Private)!.Invoke(form, null)!).GetAwaiter().GetResult();
    private static string Key(object form) => (string)form.GetType().GetField("_requestId", Private)!.GetValue(form)!;
    private static void InDatabase(AppDbContext db, Action<Action> sta, Action test)
    {
        var previous = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
        try { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", db.Database.GetDbConnection().DataSource); sta(test); }
        finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", previous); UserContext.SignOut(); }
    }
    public static async Task Run(Func<string, Func<AppDbContext, UnitOfWork, Product, Customer, Task>, Task> run, Action<Action> sta, string dataRoot)
    {
        await run("a real child process exits and its unfinished form is recovered from SQLite", async (db, uow, p, c) =>
        {
            var start = new System.Diagnostics.ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            start.ArgumentList.Add(typeof(DraftAcceptance).Assembly.Location); start.ArgumentList.Add("--draft-child"); start.ArgumentList.Add(db.Database.GetDbConnection().DataSource);
            using var child = System.Diagnostics.Process.Start(start)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)); await child.WaitForExitAsync(timeout.Token);
            Check(child.ExitCode == 0, await child.StandardError.ReadToEndAsync());
            InDatabase(db, sta, () => { var b = new StockEntryViewModel(); b.Initialization.GetAwaiter().GetResult(); Check(b.CanUseDraft && b.NotesText == "separate-process-draft" && b.Lines.Single().QuantityText == "3,125", b.DraftStatus); });
            Check(await db.StockReceiptBatches.CountAsync() == 0, "Child process executed business operation");
        });
        await run("sale draft restores raw invalid input, cart, account and original request without executing", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () =>
            {
                var a = new SaleViewModel(); a.Initialization.GetAwaiter().GetResult();
                a.Cart.Add(new CartItem { ProductId = p.Id, ProductName = p.Name, Quantity = 1.25m, UnitPrice = 600m, StockQuantity = 10 });
                a.SelectedCustomer = a.Customers.Single(x => x.Id == c.Id); a.CashReceivedText = "yanlış giriş"; a.DiscountText = "7,5";
                var b = new SaleViewModel(); b.Initialization.GetAwaiter().GetResult();
                Check(b.CanUseDraft && b.Cart.Single().Quantity == 1.25m && Key(a) == Key(b), b.DraftStatus);
                Check(b.CashReceivedText == "yanlış giriş" && b.DiscountText == "7,5" && b.SelectedCustomer?.Id == c.Id, "Raw input or customer lost");
            });
            Check(await db.Sales.CountAsync() == 0, "Restore executed a sale");
        });
        await run("customer and supplier payment drafts restore selected accounts and raw amounts", async (db, uow, p, c) =>
        {
            var supplier = await new SupplierService(uow).CreateSupplierAsync(new Supplier { Name = "Draft supplier" });
            InDatabase(db, sta, () =>
            {
                var a = new CustomerListViewModel(); a.Initialization.GetAwaiter().GetResult(); a.SelectedCustomer = a.Customers.Single(); a.PaymentAmountText = "12,34"; a.SelectedPaymentMethod = PaymentMethod.Kart;
                var b = new CustomerListViewModel(); b.Initialization.GetAwaiter().GetResult();
                Check(b.CanUseDraft && b.SelectedCustomer?.Id == c.Id && b.PaymentAmountText == "12,34" && Key(a) == Key(b) && b.SelectedPaymentMethod == PaymentMethod.Kart, b.DraftStatus);
                var s = new SupplierListViewModel(); s.Initialization.GetAwaiter().GetResult(); s.SelectedSupplier = s.Suppliers.Single(); s.PaymentAmountText = "88";
                var t = new SupplierListViewModel(); t.Initialization.GetAwaiter().GetResult();
                Check(t.CanUseDraft && t.SelectedSupplier?.Id == supplier.Id && t.PaymentAmountText == "88" && Key(s) == Key(t), t.DraftStatus);
            });
            Check(await db.OperationReceipts.CountAsync() == 0, "Restore wrote a payment");
        });
        await run("invoice draft restores multiple lines, lot dates, invalid date text and totals", async (db, uow, p, c) =>
        {
            await new SupplierService(uow).CreateSupplierAsync(new Supplier { Name = "Draft invoice" });
            await new ProductService(uow).CreateProductAsync(new Product { Name = "Draft second product", CategoryId = p.CategoryId, Barcode = "9876543210128", ProductCode = "draft-second", Unit = ProductUnit.Kilogram, PurchasePrice = 100, SalesPrice = 200 });
            InDatabase(db, sta, () =>
            {
                var a = new PurchaseInvoiceViewModel(); a.Initialization.GetAwaiter().GetResult(); a.SelectedSupplier = a.Suppliers.Single();
                a.InvoiceNumberText = "DRAFT-F"; a.NotesText = "yarım fatura"; a.PaidAmountText = "50";
                a.Lines.Single().QuantityText = "2,5"; a.Lines.Single().UnitCostText = "400"; a.Lines.Single().LotNumberText = "PARTI-A";
                a.Lines.Single().ExpiresOn = DateTime.Today.AddDays(3); a.Lines.Single().ExpiresOnText = "geçersiz tarih"; a.AddLineCommand.Execute(null);
                var b = new PurchaseInvoiceViewModel(); b.Initialization.GetAwaiter().GetResult();
                Check(b.CanUseDraft && b.Lines.Count == 2 && Key(a) == Key(b), b.DraftStatus);
                Check(b.Lines[0].QuantityText == "2,5" && b.Lines[0].LotNumberText == "PARTI-A" && b.Lines[0].ExpiresOnText == "geçersiz tarih" && b.GrandTotal == a.GrandTotal && b.InvoiceNumberText == "DRAFT-F", "Invoice state lost");
            });
            Check(await db.PurchaseInvoices.CountAsync() == 0, "Restore wrote an invoice");
        });
        await run("manual carcass draft restores source mode, costs, yields and lot metadata", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () =>
            {
                var a = new CarcassViewModel(); a.Initialization.GetAwaiter().GetResult(); a.UseInvoiceSource = false;
                a.SupplierNameText = "Taslak satıcı"; a.GrossWeightText = "10"; a.PurchasePricePerKgText = "400"; a.BatchNumberText = "K-DRAFT"; a.LotNumberText = "K-LOT";
                a.Cuts.Single().WeightText = "7,25";
                var b = new CarcassViewModel(); b.Initialization.GetAwaiter().GetResult();
                Check(b.CanUseDraft && !b.UseInvoiceSource && b.SupplierNameText == a.SupplierNameText && b.Cuts.Single().WeightText == "7,25" && b.GrossWeightText == "10" && b.LotNumberText == "K-LOT" && Key(a) == Key(b), b.DraftStatus);
            });
            Check(await db.CarcassBatches.CountAsync() == 0, "Restore transformed stock");
        });
        await run("lot disposal draft restores exact selected lot and reason without changing quantity", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () =>
            {
                var a = new StockLotViewModel(); a.Initialization.GetAwaiter().GetResult(); a.SelectedLot = a.Lots.Single(); a.DisposalQuantityText = "0,75"; a.ReasonText = "kontrol sonrası fire";
                var b = new StockLotViewModel(); b.Initialization.GetAwaiter().GetResult();
                Check(b.CanUseDraft && b.SelectedLot?.Id == a.SelectedLot.Id && b.DisposalQuantityText == "0,75" && b.ReasonText == a.ReasonText, b.DraftStatus);
            });
            Check((await db.Products.AsNoTracking().SingleAsync()).StockQuantity == 10, "Restore disposed stock");
        });
        await run("stock draft restores lines and lost commit acknowledgement is reconciled on reopening", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () =>
            {
                var fault = new FaultInternalWrite { LoseAcknowledgement = true };
                var a = new StockEntryViewModel(fault); a.Initialization.GetAwaiter().GetResult(); a.Lines.Single().QuantityText = "2"; a.InvoiceNumberText = "STOCK-DRAFT";
                var b = new StockEntryViewModel(fault); b.Initialization.GetAwaiter().GetResult();
                Check(b.CanUseDraft && b.Lines.Single().QuantityText == "2" && Key(a) == Key(b), b.DraftStatus);
                Invoke(b, "SaveGuardedAsync"); Check(b.Lines.Count == 1, "Uncertain form cleared");
                var restored = new StockEntryViewModel(); restored.Initialization.GetAwaiter().GetResult();
                Check(restored.CanUseDraft && restored.DraftStatus.Contains("Önceki işlem kayıtlı") && restored.InvoiceNumberText == "" && Key(restored) != Key(b), restored.DraftStatus);
            });
            Check(await db.StockReceiptBatches.CountAsync() == 1 && (await db.Products.AsNoTracking().SingleAsync()).StockQuantity == 12, "Duplicate stock");
        });
        await run("reopening an uncertain committed sale shows its receipt and never resells the cart", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () =>
            {
                var a = new SaleViewModel(new FaultCheckout { Fault = "uncertain" }); a.Initialization.GetAwaiter().GetResult(); a.SelectedPaymentMethod = PaymentMethod.Kart;
                a.Cart.Add(new CartItem { ProductId = p.Id, ProductName = p.Name, Quantity = 1, UnitPrice = 600, StockQuantity = 10 }); Invoke(a, "CompleteSaleAsync");
                Check(a.Cart.Count == 1, "Uncertain sale was cleared");
                var b = new SaleViewModel(); b.Initialization.GetAwaiter().GetResult();
                Check(b.CanUseDraft && b.Cart.Count == 0 && b.DraftStatus.Contains("Önceki işlem kayıtlı") && Key(a) != Key(b), b.DraftStatus);
            });
            Check(await db.Sales.CountAsync() == 1 && (await db.Products.AsNoTracking().SingleAsync()).StockQuantity == 9, "Sale duplicated");
        });
        await run("edited uncertain sale survives reopening and remains blocked instead of being erased", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () =>
            {
                var a = new SaleViewModel(new FaultCheckout { Fault = "uncertain" }); a.Initialization.GetAwaiter().GetResult(); a.SelectedPaymentMethod = PaymentMethod.Kart;
                a.Cart.Add(new CartItem { ProductId = p.Id, ProductName = p.Name, Quantity = 1, UnitPrice = 600, StockQuantity = 10 }); Invoke(a, "CompleteSaleAsync"); a.Cart.Single().Quantity = 2;
                var b = new SaleViewModel(); b.Initialization.GetAwaiter().GetResult();
                Check(!b.CanUseDraft && b.Cart.Single().Quantity == 2 && b.DraftStatus.Contains("Değiştirilmiş taslak korundu"), b.DraftStatus);
            });
            Check(await db.Sales.CountAsync() == 1, "Duplicate edited sale");
        });
        await run("committed customer payment survives restart even when debt is now settled", async (db, uow, p, c) =>
        {
            await new CustomerService(uow).AddDebtAsync(c.Id, 100);
            InDatabase(db, sta, () =>
            {
                var a = new CustomerListViewModel(new FaultInternalWrite { LoseAcknowledgement = true }); a.Initialization.GetAwaiter().GetResult(); a.SelectedCustomer = a.Customers.Single(); a.PaymentAmountText = "100"; Invoke(a, "CollectPaymentAsync");
                var b = new CustomerListViewModel(); b.Initialization.GetAwaiter().GetResult();
                Check(b.CanUseDraft && b.PaymentAmountText == "" && b.DraftStatus.Contains("Önceki işlem kayıtlı"), b.DraftStatus);
            });
            Check((await db.Customers.AsNoTracking().SingleAsync()).TotalDebt == 0 && await db.OperationReceipts.CountAsync() == 1, "Payment duplicated");
        });
        await run("draft write failure stops business dispatch and preserves the entered cart", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () =>
            {
                var store = new FaultDraftStore(); var op = new FaultCheckout(); var a = new SaleViewModel(op, store); a.Initialization.GetAwaiter().GetResult();
                a.Cart.Add(new CartItem { ProductId = p.Id, Quantity = 1, UnitPrice = 600, StockQuantity = 10 }); a.SelectedPaymentMethod = PaymentMethod.Kart;
                store.Fail = true; Invoke(a, "CompleteSaleAsync");
                Check(!a.CanUseDraft && a.Cart.Count == 1 && op.SaveCalls == 0, "Failed draft still dispatched sale");
                store.Fail = false; a.RetryDraftCommand.Execute(null); Check(a.CanUseDraft, a.DraftStatus);
            });
            Check(await db.Sales.CountAsync() == 0, "Write failure created sale");
        });
        await run("failed draft cleanup after confirmed sale clears the UI and reconciles on reopening", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () =>
            {
                var store = new FaultDraftStore(); var op = new CleanupFaultCheckout(store); var a = new SaleViewModel(op, store); a.Initialization.GetAwaiter().GetResult();
                a.Cart.Add(new CartItem { ProductId = p.Id, Quantity = 1, UnitPrice = 600, StockQuantity = 10 }); a.SelectedPaymentMethod = PaymentMethod.Kart; Invoke(a, "CompleteSaleAsync");
                Check(a.Cart.Count == 0 && !a.CanUseDraft && store.Load("sale")!.PayloadJson != null, "Known committed cart left available");
                var b = new SaleViewModel(); b.Initialization.GetAwaiter().GetResult(); Check(b.CanUseDraft && b.Cart.Count == 0 && b.DraftStatus.Contains("Önceki işlem kayıtlı"), b.DraftStatus);
            });
            Check(await db.Sales.CountAsync() == 1, "Cleanup error duplicated sale");
        });
        await run("reopened invoice and manual carcass reconcile committed documents without repeating stock", async (db, uow, p, c) =>
        {
            await new SupplierService(uow).CreateSupplierAsync(new Supplier { Name = "Recovery documents" });
            InDatabase(db, sta, () =>
            {
                var fault = new FaultInternalWrite { LoseAcknowledgement = true }; var invoice = new PurchaseInvoiceViewModel(fault); invoice.Initialization.GetAwaiter().GetResult(); invoice.SelectedSupplier = invoice.Suppliers.Single(); invoice.InvoiceNumberText = "RECOVERY-F"; invoice.Lines.Single().QuantityText = "2";
                Invoke(invoice, "SaveAsync"); var recoveredInvoice = new PurchaseInvoiceViewModel(); recoveredInvoice.Initialization.GetAwaiter().GetResult();
                Check(recoveredInvoice.CanUseDraft && recoveredInvoice.InvoiceNumberText == "" && recoveredInvoice.DraftStatus.Contains("Önceki işlem kayıtlı"), recoveredInvoice.DraftStatus);
                var carcass = new CarcassViewModel(fault); carcass.Initialization.GetAwaiter().GetResult(); carcass.UseInvoiceSource = false; carcass.SupplierNameText = "Elle giriş"; carcass.GrossWeightText = "2"; carcass.PurchasePricePerKgText = "400"; carcass.Cuts.Single().WeightText = "1,5";
                Invoke(carcass, "SaveAsync"); var recoveredCarcass = new CarcassViewModel(); recoveredCarcass.Initialization.GetAwaiter().GetResult();
                Check(recoveredCarcass.CanUseDraft && recoveredCarcass.GrossWeightText == "0" && recoveredCarcass.DraftStatus.Contains("Önceki işlem kayıtlı"), recoveredCarcass.DraftStatus);
            });
            Check(await db.PurchaseInvoices.CountAsync() == 1 && await db.CarcassBatches.CountAsync() == 1 && await db.OperationReceipts.CountAsync() == 2, "Document replayed");
        });
        await run("inactive draft product stays visible with its original id and is rejected by the backend", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () => { var a = new StockEntryViewModel(); a.Initialization.GetAwaiter().GetResult(); a.Lines.Single().QuantityText = "2"; });
            p.IsActive = false; await db.SaveChangesAsync();
            InDatabase(db, sta, () =>
            {
                var b = new StockEntryViewModel(); b.Initialization.GetAwaiter().GetResult(); Check(b.CanUseDraft && b.Lines.Single().ProductId == p.Id && b.Products.Any(x => x.Id == p.Id), b.DraftStatus);
                Invoke(b, "SaveGuardedAsync"); Check(b.Lines.Count == 1, "Inactive product accepted");
            });
            Check(await db.StockReceiptBatches.CountAsync() == 0, "Inactive product stocked");
        });
        await run("stale form cannot overwrite or clear the newer draft revision", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () =>
            {
                var a = new StockEntryViewModel(); a.Initialization.GetAwaiter().GetResult(); a.NotesText = "ilk";
                var b = new StockEntryViewModel(); b.Initialization.GetAwaiter().GetResult(); b.NotesText = "son taslak";
                a.NotesText = "eski pencere"; a.ClearCommand.Execute(null);
                Check(!a.CanUseDraft && new FormDraftStore().Load("stock")!.PayloadJson!.Contains("son taslak"), "Stale overwrite/reset accepted");
            });
            await Task.CompletedTask;
        });
        await run("corrupt draft stays unchanged and blocks submitting until explicitly discarded", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () =>
            {
                var store = new FormDraftStore(); store.Save("sale", 0, Guid.NewGuid().ToString("N"), "{bozuk", null, null);
                var op = new FaultCheckout(); var a = new SaleViewModel(op); a.Initialization.GetAwaiter().GetResult(); a.RetryDraftCommand.Execute(null);
                Check(!a.CanUseDraft && store.Load("sale")!.PayloadJson == "{bozuk" && op.SaveCalls == 0, "Corrupt draft erased");
                a.NewSale();
                Check(a.CanUseDraft && store.Load("sale")!.PayloadJson == null, "Explicit reset failed");
            });
            Check(await db.FormDraftArchives.CountAsync() == 1 && (await db.FormDraftArchives.SingleAsync()).PayloadJson == "{bozuk", "Raw draft not archived");
        });
        await run("draft tombstones prevent stale ABA reuse and user identity is captured on creation", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () =>
            {
                UserContext.SignIn(new User { Id = 11, Username = "draft-a", Role = UserRole.Admin }); var a = new FormDraftStore();
                a.Save("sale", 0, null, "old", null, null); a.Save("sale", 1, null, null, null, null, true);
                UserContext.SignIn(new User { Id = 22, Username = "draft-b", Role = UserRole.Admin }); var b = new FormDraftStore();
                Check(b.Load("sale") == null && a.Load("sale")!.Revision == 2, "User scope leaked");
                var rejected = false; try { a.Save("sale", 0, null, "stale", null, null); } catch (DraftConflictException) { rejected = true; }
                Check(rejected && a.Load("sale")!.PayloadJson == null, "ABA accepted");
            });
            await Task.CompletedTask;
        });
        await run("backup and separate restore preserve drafts and their operation receipts together", async (db, uow, p, c) =>
        {
            var key = Guid.NewGuid().ToString("N");
            await new StockService(uow).ReceiveStockAsync(new[] { new StockEntryLine { ProductId = p.Id, Quantity = 1, UnitCost = 400 } }, "BACKUP-STOCK", null, requestId: key);
            InDatabase(db, sta, () => new FormDraftStore().Save("stock", 0, key, "backup-draft", "submitted-proof", "StockReceipt"));
            var source = db.Database.GetDbConnection().DataSource;
            var backup = await new BackupService(source, Path.Combine(dataRoot, "draft-backups")).CreateBackupAsync(BackupKind.Manuel);
            var destination = Path.Combine(dataRoot, Guid.NewGuid() + "-draft-restored.db"); await new BackupService(destination).RestoreAsync(backup.FilePath, false);
            using var restored = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=" + destination).Options);
            Check((await restored.FormDrafts.SingleAsync()).PayloadJson == "backup-draft" && (await restored.OperationReceipts.SingleAsync()).RequestId == key && await restored.StockReceiptBatches.CountAsync() == 1, "Backup lost draft or receipt");
        });
        await run("supplier payment and lot disposal recover committed results after reopening", async (db, uow, p, c) =>
        {
            var supplier = await new SupplierService(uow).CreateSupplierAsync(new Supplier { Name = "Supplier recovery" });
            await new SupplierService(uow).CreatePurchaseInvoiceAsync(new PurchaseInvoice { SupplierId = supplier.Id, InvoiceNumber = "SUPPLIER-RECOVERY", InvoiceDate = DateTime.Today }, new[] { new PurchaseInvoiceLineInput { ProductId = p.Id, Quantity = 1, UnitCost = 400 } });
            InDatabase(db, sta, () =>
            {
                var a = new SupplierListViewModel(new FaultInternalWrite { LoseAcknowledgement = true }); a.Initialization.GetAwaiter().GetResult(); a.SelectedSupplier = a.Suppliers.Single(); a.PaymentAmountText = "100"; Invoke(a, "RecordPaymentAsync");
                var b = new SupplierListViewModel(); b.Initialization.GetAwaiter().GetResult(); Check(b.CanUseDraft && b.PaymentAmountText == "" && b.DraftStatus.Contains("Önceki işlem kayıtlı"), b.DraftStatus);
                var fire = new StockLotViewModel(new FaultLotDisposal { LoseAcknowledgement = true }); fire.Initialization.GetAwaiter().GetResult(); fire.SelectedLot = fire.Lots.First(); fire.DisposalQuantityText = "1"; fire.ReasonText = "Fire kabul kontrolü"; Invoke(fire, "DisposeAsync");
                var recovered = new StockLotViewModel(); recovered.Initialization.GetAwaiter().GetResult(); Check(recovered.CanUseDraft && recovered.DisposalQuantityText == "" && recovered.DraftStatus.Contains("Önceki işlem kayıtlı"), recovered.DraftStatus);
            });
            Check(await db.OperationReceipts.CountAsync() == 2 && (await db.Products.AsNoTracking().SingleAsync()).StockQuantity == 10, "Payment or disposal repeated");
        });
        await run("unsupported draft schema and missing request id freeze the form without overwriting data", async (db, uow, p, c) =>
        {
            InDatabase(db, sta, () =>
            {
                var a = new StockEntryViewModel(); a.Initialization.GetAwaiter().GetResult(); a.NotesText = "schema-proof";
                var store = new FormDraftStore(); var row = store.Load("stock")!;
                using (var context = new AppDbContext()) context.Database.ExecuteSqlRaw("UPDATE FormDrafts SET SchemaVersion = 99");
                var unsupported = new StockEntryViewModel(); unsupported.Initialization.GetAwaiter().GetResult(); Check(!unsupported.CanUseDraft && store.Load("stock")!.PayloadJson == row.PayloadJson, "Unknown schema erased");
                var snapshot = JsonSerializer.Deserialize<DraftSnapshot>(row.PayloadJson!)!; snapshot.RequestId = "";
                var payload = JsonSerializer.Serialize(snapshot);
                using (var context = new AppDbContext()) context.Database.ExecuteSqlInterpolated($"UPDATE FormDrafts SET SchemaVersion = 1, PayloadJson = {payload}, RequestId = NULL");
                var invalidKey = new StockEntryViewModel(); invalidKey.Initialization.GetAwaiter().GetResult(); Check(!invalidKey.CanUseDraft && store.Load("stock")!.PayloadJson == payload, "Missing request id accepted");
            });
            await Task.CompletedTask;
        });
        await run("draft store keeps its original database when ambient database selection changes", async (db, uow, p, c) =>
        {
            var otherPath = Path.Combine(dataRoot, Guid.NewGuid() + "-other-draft.db");
            using (var other = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=" + otherPath).Options)) await other.Database.EnsureCreatedAsync();
            InDatabase(db, sta, () =>
            {
                var store = new FormDraftStore(); var original = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
                try { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", otherPath); store.Save("sale", 0, null, "captured-database", null, null); Check(new FormDraftStore().Load("sale") == null && store.Load("sale")!.PayloadJson == "captured-database", "Draft changed database"); }
                finally { Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH", original); }
            });
        });
        await run("quick stock keyed retry reuses its document while changed input is rejected", async (db, uow, p, c) =>
        {
            var service = new StockService(uow); var key = Guid.NewGuid().ToString("N"); var lines = new[] { new StockEntryLine { ProductId = p.Id, Quantity = 2, UnitCost = 400, LotNumber = "KEY-LOT" } };
            var a = await service.ReceiveStockAsync(lines, "KEY-STOCK", "test", requestId: key); var b = await service.ReceiveStockAsync(lines, "KEY-STOCK", "test", requestId: key);
            Check(a.ReferenceNumber == b.ReferenceNumber && await db.StockReceiptBatches.CountAsync() == 1 && p.StockQuantity == 12, "Stock replay duplicated");
            lines[0].Quantity = 3; var rejected = false;
            try { await service.ReceiveStockAsync(lines, "KEY-STOCK", "test", requestId: key); } catch (OperationConflictException) { rejected = true; }
            Check(rejected && p.StockQuantity == 12 && await db.OperationReceipts.CountAsync() == 1, "Changed stock retry accepted");
        });
    }
}

internal sealed class FaultDraftStore : FormDraftStore
{
    public bool Fail { get; set; }
    public override long Save(string kind, long revision, string? requestId, string? payload, string? submittedIdentity, string? submittedScope, bool archive = false) =>
        Fail ? throw new IOException("Injected draft disk write failure") : base.Save(kind, revision, requestId, payload, submittedIdentity, submittedScope, archive);
}

internal sealed class CleanupFaultCheckout(FaultDraftStore store) : SaleCheckoutOperations
{
    public override async Task<Sale> SaveAsync(Sale sale) { var saved = await base.SaveAsync(sale); store.Fail = true; return saved; }
}
