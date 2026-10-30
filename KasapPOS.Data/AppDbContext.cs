using KasapPOS.Core;
using Microsoft.EntityFrameworkCore;

namespace KasapPOS.Data;

public class AppDbContext : DbContext
{
    public AppDbContext()
    {
    }

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<FormDraft> FormDrafts { get; set; }
    public DbSet<FormDraftArchive> FormDraftArchives { get; set; }
    public DbSet<StockReceiptBatch> StockReceiptBatches { get; set; }
    public DbSet<StockLot> StockLots { get; set; }
    public DbSet<StockLotEntry> StockLotEntries { get; set; }
    public DbSet<OperationReceipt> OperationReceipts { get; set; }
    public DbSet<Product> Products { get; set; }
    public DbSet<Category> Categories { get; set; }
    public DbSet<Customer> Customers { get; set; }
    public DbSet<Sale> Sales { get; set; }
    public DbSet<SaleItem> SaleItems { get; set; }
    public DbSet<SaleRefund> SaleRefunds { get; set; }
    public DbSet<Payment> Payments { get; set; }
    public DbSet<StockMovement> StockMovements { get; set; }
    public DbSet<User> Users { get; set; }
    public DbSet<CustomerTransaction> CustomerTransactions { get; set; }
    public DbSet<AppSetting> AppSettings { get; set; }
    public DbSet<AuditLog> AuditLogs { get; set; }
    public DbSet<CarcassBatch> CarcassBatches { get; set; }
    public DbSet<CarcassCut> CarcassCuts { get; set; }
    public DbSet<FinanceTransaction> FinanceTransactions { get; set; }
    public DbSet<Supplier> Suppliers { get; set; }
    public DbSet<PurchaseInvoice> PurchaseInvoices { get; set; }
    public DbSet<PurchaseInvoiceItem> PurchaseInvoiceItems { get; set; }
    public DbSet<SupplierTransaction> SupplierTransactions { get; set; }
    public DbSet<CashRegisterSession> CashRegisterSessions { get; set; }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (optionsBuilder.IsConfigured)
        {
            return;
        }

        var overridePath = Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");
        var dbPath = Path.GetFullPath(!string.IsNullOrWhiteSpace(overridePath)
            ? overridePath
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KasapPOS",
                "kasappos.db"));

        var directory = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        optionsBuilder.UseSqlite($"Data Source={dbPath}");
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Product
        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasIndex(e => e.Barcode)
                .IsUnique()
                .HasFilter("\"IsDeleted\" = 0");
            entity.HasIndex(e => e.ProductCode)
                .IsUnique()
                .HasFilter("\"IsDeleted\" = 0");
            entity.Ignore(e => e.IsLowStock);
            entity.Property(e => e.PurchasePrice).HasPrecision(18, 4);
            entity.Property(e => e.SalesPrice).HasPrecision(18, 4);
            entity.Property(e => e.VatRate).HasPrecision(5, 2);
            entity.Property(e => e.StockQuantity).HasPrecision(18, 4);
            entity.Property(e => e.MinStockLevel).HasPrecision(18, 4);
        });

        // Sale
        modelBuilder.Entity<Sale>(entity =>
        {
            entity.HasIndex(e => e.ClientRequestId).IsUnique().HasFilter("\"ClientRequestId\" IS NOT NULL");
            entity.HasIndex(e => e.SaleNumber)
                .IsUnique()
                .HasFilter("\"IsDeleted\" = 0");
            entity.HasIndex(e => e.SaleDate);
            entity.HasIndex(e => e.Status);
            entity.Property(e => e.TotalAmount).HasPrecision(18, 4);
            entity.Property(e => e.DiscountAmount).HasPrecision(18, 4);
            entity.Property(e => e.TaxAmount).HasPrecision(18, 4);
            entity.Property(e => e.PaidAmount).HasPrecision(18, 4);
            entity.Property(e => e.ChangeAmount).HasPrecision(18, 4);
            entity.Property(e => e.RefundedAmount).HasPrecision(18, 4);
            entity.HasOne(e => e.Customer)
                .WithMany(c => c.Sales)
                .HasForeignKey(e => e.CustomerId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // SaleItem
        modelBuilder.Entity<SaleItem>(entity =>
        {
            entity.Property(e => e.UnitPrice).HasPrecision(18, 4);
            entity.Property(e => e.Quantity).HasPrecision(18, 4);
            entity.Property(e => e.TotalPrice).HasPrecision(18, 4);
            entity.Property(e => e.VatRate).HasPrecision(5, 2);
            entity.Property(e => e.VatAmount).HasPrecision(18, 4);
            entity.Property(e => e.CostPrice).HasPrecision(18, 4);
            entity.Property(e => e.CostAmount).HasPrecision(18, 4);
            entity.HasOne(e => e.Product)
                .WithMany(p => p.SaleItems)
                .HasForeignKey(e => e.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OperationReceipt>(entity =>
        {
            entity.HasIndex(r => r.RequestId).IsUnique();
            entity.Property(r => r.RequestId).HasMaxLength(32);
            entity.Property(r => r.Scope).HasMaxLength(50);
        });
        modelBuilder.Entity<SaleRefund>(entity =>
        {
            entity.HasOne(e => e.Sale).WithMany(s => s.Refunds)
                .HasForeignKey(e => e.SaleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SaleItem>().WithMany().HasForeignKey(e => e.SaleItemId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.OccurredAt);
            entity.HasIndex(e => new { e.SaleId, e.OperationId, e.SaleItemId }).IsUnique();
            entity.Property(e => e.Amount).HasPrecision(18, 4);
            entity.Property(e => e.Quantity).HasPrecision(18, 4);
            entity.Property(e => e.TaxAmount).HasPrecision(18, 4);
            entity.Property(e => e.CostAmount).HasPrecision(18, 4);
        });

        // Customer
        modelBuilder.Entity<Customer>(entity =>
        {
            entity.Property(e => e.TotalDebt).HasPrecision(18, 4);
        });

        // Payment
        modelBuilder.Entity<Payment>(entity =>
        {
            entity.Property(e => e.Amount).HasPrecision(18, 4);
            entity.HasOne(e => e.Sale)
                .WithMany(s => s.Payments)
                .HasForeignKey(e => e.SaleId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(e => e.Customer)
                .WithMany(c => c.Payments)
                .HasForeignKey(e => e.CustomerId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // StockMovement
        modelBuilder.Entity<StockMovement>(entity =>
        {
            entity.Property(e => e.Quantity).HasPrecision(18, 4);
            entity.Property(e => e.StockBefore).HasPrecision(18, 4);
            entity.Property(e => e.StockAfter).HasPrecision(18, 4);
        });

        // CustomerTransaction
        modelBuilder.Entity<CustomerTransaction>(entity =>
        {
            entity.Property(e => e.Amount).HasPrecision(18, 4);
            entity.HasOne(e => e.Customer)
                .WithMany(c => c.Transactions)
                .HasForeignKey(e => e.CustomerId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.Sale)
                .WithMany()
                .HasForeignKey(e => e.SaleId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(e => e.Payment)
                .WithMany()
                .HasForeignKey(e => e.PaymentId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasIndex(e => e.TransactionDate);
        });

        // User
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasIndex(e => e.Username)
                .IsUnique()
                .HasFilter("\"IsDeleted\" = 0");
        });

        // AppSetting
        modelBuilder.Entity<AppSetting>(entity =>
        {
            entity.HasIndex(e => e.Key)
                .IsUnique()
                .HasFilter("\"IsDeleted\" = 0");
        });

        // AuditLog
        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.Property(e => e.Amount).HasPrecision(18, 4);
            entity.HasIndex(e => e.CreatedAt);
            entity.HasIndex(e => e.ActionName);
        });

        modelBuilder.Entity<FormDraft>().HasIndex(d => d.ScopeKey).IsUnique();
        modelBuilder.Entity<FormDraftArchive>().HasIndex(d => d.ScopeKey);
        modelBuilder.Entity<StockReceiptBatch>().Property(d => d.TotalCost).HasPrecision(18, 4);
        modelBuilder.Entity<StockReceiptBatch>().Property(d => d.TotalQuantity).HasPrecision(18, 4);
        modelBuilder.Entity<StockLot>(e =>
        {
            e.HasOne(l => l.Product).WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.ParentLot).WithMany().HasForeignKey(l => l.ParentLotId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(l => new { l.ProductId, l.ExpiresOn });
            e.HasIndex(l => new { l.SourceType, l.SourceId, l.SourceLineId });
            e.Property(l => l.ReceivedQuantity).HasPrecision(18, 4);
            e.Property(l => l.RemainingQuantity).HasPrecision(18, 4);
        });
        modelBuilder.Entity<StockLotEntry>(e =>
        {
            e.HasOne(l => l.StockLot).WithMany().HasForeignKey(l => l.StockLotId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.StockMovement).WithMany().HasForeignKey(l => l.StockMovementId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SaleItem>().WithMany().HasForeignKey(l => l.SaleItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockLotEntry>().WithMany().HasForeignKey(l => l.ReturnOfEntryId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(l => new { l.SaleItemId, l.Kind });
            e.HasIndex(l => l.StockMovementId);
            e.Property(l => l.Quantity).HasPrecision(18, 4);
        });

        // CarcassBatch
        modelBuilder.Entity<CarcassBatch>(entity =>
        {
            entity.HasIndex(e => e.BatchNumber)
                .IsUnique()
                .HasFilter("\"IsDeleted\" = 0");
            entity.HasIndex(e => e.EntryDate);
            entity.Property(e => e.GrossWeight).HasPrecision(18, 4);
            entity.Property(e => e.PurchasePricePerKg).HasPrecision(18, 4);
            entity.Property(e => e.TotalCost).HasPrecision(18, 4);
            entity.HasMany(e => e.Cuts)
                .WithOne(c => c.CarcassBatch)
                .HasForeignKey(c => c.CarcassBatchId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CarcassBatch>().HasOne(b => b.SourceInvoiceItem).WithMany()
            .HasForeignKey(b => b.PurchaseInvoiceItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CarcassBatch>().HasOne(b => b.SourceProduct).WithMany()
            .HasForeignKey(b => b.SourceProductId).OnDelete(DeleteBehavior.Restrict);

        // CarcassCut
        modelBuilder.Entity<CarcassCut>(entity =>
        {
            entity.Property(e => e.Weight).HasPrecision(18, 4);
            entity.Property(e => e.CostPerKg).HasPrecision(18, 4);
            entity.Property(e => e.TotalCost).HasPrecision(18, 4);
            entity.Property(e => e.PreviousPurchasePrice).HasPrecision(18, 4);
            entity.Property(e => e.PreviousStock).HasPrecision(18, 4);
            entity.HasOne(e => e.Product)
                .WithMany()
                .HasForeignKey(e => e.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.CarcassBatchId);
            entity.HasIndex(e => e.ProductId);
        });

        // FinanceTransaction
        modelBuilder.Entity<FinanceTransaction>(entity =>
        {
            entity.Property(e => e.Amount).HasPrecision(18, 4);
            entity.HasIndex(e => e.TransactionDate);
            entity.HasIndex(e => e.AccountType);
            entity.HasIndex(e => e.Type);
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // Supplier
        modelBuilder.Entity<Supplier>(entity =>
        {
            entity.Property(e => e.TotalDebt).HasPrecision(18, 4);
            entity.HasIndex(e => e.Name);
        });

        // PurchaseInvoice
        modelBuilder.Entity<PurchaseInvoice>(entity =>
        {
            entity.HasIndex(e => new { e.SupplierId, e.InvoiceNumber })
                .IsUnique()
                .HasFilter("\"IsDeleted\" = 0");
            entity.HasIndex(e => e.InvoiceDate);
            entity.HasIndex(e => e.Status);
            entity.Property(e => e.Subtotal).HasPrecision(18, 4);
            entity.Property(e => e.VatAmount).HasPrecision(18, 4);
            entity.Property(e => e.TotalAmount).HasPrecision(18, 4);
            entity.Property(e => e.PaidAmount).HasPrecision(18, 4);
            entity.HasOne(e => e.Supplier)
                .WithMany(s => s.PurchaseInvoices)
                .HasForeignKey(e => e.SupplierId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // PurchaseInvoiceItem
        modelBuilder.Entity<PurchaseInvoiceItem>(entity =>
        {
            entity.Property(e => e.Quantity).HasPrecision(18, 4);
            entity.Property(e => e.UnitCost).HasPrecision(18, 4);
            entity.Property(e => e.VatRate).HasPrecision(5, 2);
            entity.Property(e => e.NetAmount).HasPrecision(18, 4);
            entity.Property(e => e.VatAmount).HasPrecision(18, 4);
            entity.Property(e => e.TotalAmount).HasPrecision(18, 4);
            entity.Property(e => e.PreviousStock).HasPrecision(18, 4);
            entity.Property(e => e.PreviousPurchasePrice).HasPrecision(18, 4);
            entity.HasOne(e => e.PurchaseInvoice)
                .WithMany(i => i.Items)
                .HasForeignKey(e => e.PurchaseInvoiceId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.Product)
                .WithMany()
                .HasForeignKey(e => e.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.PurchaseInvoiceId);
            entity.HasIndex(e => e.ProductId);
        });

        // SupplierTransaction
        modelBuilder.Entity<SupplierTransaction>(entity =>
        {
            entity.Property(e => e.Amount).HasPrecision(18, 4);
            entity.HasIndex(e => e.SupplierId);
            entity.HasIndex(e => e.TransactionDate);
            entity.HasIndex(e => e.PurchaseInvoiceId);
            entity.HasOne(e => e.Supplier)
                .WithMany(s => s.Transactions)
                .HasForeignKey(e => e.SupplierId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.PurchaseInvoice)
                .WithMany()
                .HasForeignKey(e => e.PurchaseInvoiceId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // CashRegisterSession
        modelBuilder.Entity<CashRegisterSession>(entity =>
        {
            entity.Property(e => e.OpeningBalance).HasPrecision(18, 4);
            entity.Property(e => e.ExpectedCash).HasPrecision(18, 4);
            entity.Property(e => e.CountedCash).HasPrecision(18, 4);
            entity.Property(e => e.Difference).HasPrecision(18, 4);
            entity.HasIndex(e => e.OpenedAt);
        });
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        SaveChangesAsync(true, cancellationToken);

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        SaveChangesAsync(acceptAllChangesOnSuccess).GetAwaiter().GetResult();

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureRefundsAreAppendOnly();
        var owned = Database.CurrentTransaction == null
            ? await Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false) : null;
        try
        {
            await InventoryLots.ApplyAsync(this, cancellationToken).ConfigureAwait(false);
            EnsureRefundsAreAppendOnly(lotChangesAllowed: true);
            foreach (var entry in ChangeTracker.Entries<BaseEntity>())
            {
                if (entry.State == EntityState.Added) { entry.Entity.CreatedAt = DateTime.Now; entry.Entity.IsDeleted = false; }
                if (entry.State == EntityState.Modified) entry.Entity.UpdatedAt = DateTime.Now;
            }
            var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
            if (owned != null) await owned.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch
        {
            if (owned != null) { await owned.RollbackAsync(cancellationToken).ConfigureAwait(false); ChangeTracker.Clear(); }
            throw;
        }
        finally { if (owned != null) await owned.DisposeAsync().ConfigureAwait(false); }
    }

    private void EnsureRefundsAreAppendOnly(bool lotChangesAllowed = false)
    {
        if (ChangeTracker.Entries<StockLotEntry>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Kaydedilmiş parti hareketi değiştirilemez veya silinemez.");
        if (!lotChangesAllowed && (ChangeTracker.Entries<StockLotEntry>().Any(e => e.State == EntityState.Added) ||
            ChangeTracker.Entries<StockLot>().Any(e => e.State == EntityState.Added)))
            throw new InvalidOperationException("Parti ve parti hareketi yalnızca stok işlemiyle oluşturulabilir.");
        if (!lotChangesAllowed && ChangeTracker.Entries<StockLot>().Any(e => e.State == EntityState.Modified && e.Property(l => l.RemainingQuantity).IsModified))
            throw new InvalidOperationException("Parti miktarı yalnızca stok hareketiyle değiştirilebilir.");
        foreach (var lot in ChangeTracker.Entries<StockLot>())
        {
            if (lot.State == EntityState.Deleted || (lot.State == EntityState.Modified &&
                lot.Properties.Any(p => p.IsModified && p.Metadata.Name is not ("RemainingQuantity" or "IsOnHold" or "HoldReason" or "UpdatedAt"))))
                throw new InvalidOperationException("Kaydedilmiş partinin kaynak, tarih ve giriş bilgileri değiştirilemez.");
        }
        if (ChangeTracker.Entries<OperationReceipt>().Any(e =>
            e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Kaydedilmiş işlem makbuzu değiştirilemez veya silinemez.");
        if (ChangeTracker.Entries<SaleRefund>().Any(e =>
            e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Kaydedilmiş iade hareketi değiştirilemez veya silinemez.");
    }
}
