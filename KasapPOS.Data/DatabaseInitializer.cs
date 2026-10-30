using System.Data;
using System.Data.Common;
using KasapPOS.Core;
using Microsoft.EntityFrameworkCore;

namespace KasapPOS.Data;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(AppDbContext context)
    {
        await context.Database.EnsureCreatedAsync();
        await ApplySchemaUpgradesAsync(context);
        await InitializeLotBaselineAsync(context);
        await UpgradeRefundHistoryAsync(context);
        await SeedAsync(context);
    }

    private static async Task InitializeLotBaselineAsync(AppDbContext context)
    {
        await using var transaction = await context.Database.BeginTransactionAsync();
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO StockLots (ProductId, LotNumber, ReceivedQuantity, RemainingQuantity, SourceType,
                IsOnHold, CreatedAt, IsActive, IsDeleted)
            SELECT p.Id, 'ESKI-' || p.Id, p.StockQuantity, p.StockQuantity, 'LegacyOpening',
                0, datetime('now', 'localtime'), 1, 0 FROM Products p
            WHERE CAST(p.StockQuantity AS REAL) > 0 AND NOT EXISTS (SELECT 1 FROM StockLots l WHERE l.ProductId = p.Id);
            INSERT INTO StockLotEntries (StockLotId, Quantity, Kind, OccurredAt, CreatedAt, IsActive, IsDeleted)
            SELECT l.Id, l.ReceivedQuantity, 'LegacyOpening', l.CreatedAt, datetime('now', 'localtime'), 1, 0
            FROM StockLots l WHERE l.SourceType = 'LegacyOpening'
                AND NOT EXISTS (SELECT 1 FROM StockLotEntries e WHERE e.StockLotId = l.Id);
            """);
        await transaction.CommitAsync();
    }

    private static async Task UpgradeRefundHistoryAsync(AppDbContext context)
    {
        await using var transaction = await context.Database.BeginTransactionAsync();
        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "SaleRefunds" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_SaleRefunds" PRIMARY KEY AUTOINCREMENT,
                "SaleId" INTEGER NOT NULL,
                "SaleItemId" INTEGER NULL,
                "OperationId" TEXT NOT NULL,
                "OccurredAt" TEXT NULL,
                "IsLegacy" INTEGER NOT NULL,
                "Kind" INTEGER NOT NULL,
                "ProductId" INTEGER NULL,
                "ProductName" TEXT NOT NULL,
                "Unit" TEXT NOT NULL,
                "Quantity" TEXT NOT NULL,
                "Amount" TEXT NOT NULL,
                "TaxAmount" TEXT NOT NULL,
                "CostAmount" TEXT NOT NULL,
                "Username" TEXT NOT NULL,
                "Reason" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "IsDeleted" INTEGER NOT NULL,
                FOREIGN KEY ("SaleId") REFERENCES "Sales" ("Id") ON DELETE RESTRICT,
                FOREIGN KEY ("SaleItemId") REFERENCES "SaleItems" ("Id") ON DELETE RESTRICT
            );
            CREATE INDEX IF NOT EXISTS "IX_SaleRefunds_OccurredAt" ON "SaleRefunds" ("OccurredAt");
            CREATE INDEX IF NOT EXISTS "IX_SaleRefunds_SaleItemId" ON "SaleRefunds" ("SaleItemId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_SaleRefunds_SaleId_OperationId_SaleItemId"
                ON "SaleRefunds" ("SaleId", "OperationId", "SaleItemId");
            """);
        var legacySales = await context.Sales.Include(s => s.Items).Include(s => s.Refunds)
            .Where(s => !s.IsDeleted &&
                (s.Status != SaleStatus.Tamamlandi || s.RefundedAmount != 0 ||
                 s.Items.Any(i => i.RefundedQuantity != 0 || i.RefundedAmount != 0)))
            .ToListAsync();
        foreach (var sale in legacySales)
            context.SaleRefunds.AddRange(SaleRefundHistory.LegacyBaseline(sale));
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private static async Task ApplySchemaUpgradesAsync(AppDbContext context)
    {
        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "OperationReceipts" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_OperationReceipts" PRIMARY KEY AUTOINCREMENT,
                "RequestId" TEXT NOT NULL, "Scope" TEXT NOT NULL,
                "Fingerprint" TEXT NOT NULL, "AppliedFingerprint" TEXT NOT NULL,
                "ResultId" INTEGER NOT NULL, "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL, "IsActive" INTEGER NOT NULL, "IsDeleted" INTEGER NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_OperationReceipts_RequestId" ON "OperationReceipts" ("RequestId");
            """);
        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS StockLots (
                Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, ProductId INTEGER NOT NULL,
                LotNumber TEXT NOT NULL, ProductionDate TEXT NULL, ExpiresOn TEXT NULL,
                ReceivedQuantity TEXT NOT NULL, RemainingQuantity TEXT NOT NULL, IsOnHold INTEGER NOT NULL,
                HoldReason TEXT NULL, SourceType TEXT NOT NULL, SourceId INTEGER NULL, SourceLineId INTEGER NULL,
                ParentLotId INTEGER NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NULL,
                IsActive INTEGER NOT NULL, IsDeleted INTEGER NOT NULL,
                FOREIGN KEY (ProductId) REFERENCES Products(Id) ON DELETE RESTRICT,
                FOREIGN KEY (ParentLotId) REFERENCES StockLots(Id) ON DELETE RESTRICT);
            CREATE INDEX IF NOT EXISTS IX_StockLots_ProductId_ExpiresOn ON StockLots(ProductId, ExpiresOn);
            CREATE INDEX IF NOT EXISTS IX_StockLots_SourceType_SourceId_SourceLineId ON StockLots(SourceType, SourceId, SourceLineId);
            CREATE INDEX IF NOT EXISTS IX_StockLots_ParentLotId ON StockLots(ParentLotId);
            CREATE TABLE IF NOT EXISTS StockLotEntries (
                Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, StockLotId INTEGER NOT NULL, Quantity TEXT NOT NULL,
                Kind TEXT NOT NULL, StockMovementId INTEGER NULL, SaleItemId INTEGER NULL, ReturnOfEntryId INTEGER NULL,
                OccurredAt TEXT NOT NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NULL,
                IsActive INTEGER NOT NULL, IsDeleted INTEGER NOT NULL,
                FOREIGN KEY (StockLotId) REFERENCES StockLots(Id) ON DELETE RESTRICT,
                FOREIGN KEY (StockMovementId) REFERENCES StockMovements(Id) ON DELETE RESTRICT,
                FOREIGN KEY (SaleItemId) REFERENCES SaleItems(Id) ON DELETE RESTRICT,
                FOREIGN KEY (ReturnOfEntryId) REFERENCES StockLotEntries(Id) ON DELETE RESTRICT);
            CREATE INDEX IF NOT EXISTS IX_StockLotEntries_StockLotId ON StockLotEntries(StockLotId);
            CREATE INDEX IF NOT EXISTS IX_StockLotEntries_StockMovementId ON StockLotEntries(StockMovementId);
            CREATE INDEX IF NOT EXISTS IX_StockLotEntries_SaleItemId_Kind ON StockLotEntries(SaleItemId, Kind);
            CREATE INDEX IF NOT EXISTS IX_StockLotEntries_ReturnOfEntryId ON StockLotEntries(ReturnOfEntryId);
            """);
        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS FormDrafts (
                Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, ScopeKey TEXT NOT NULL,
                Revision INTEGER NOT NULL, SchemaVersion INTEGER NOT NULL, RequestId TEXT NULL,
                PayloadJson TEXT NULL, SubmittedIdentity TEXT NULL, SubmittedScope TEXT NULL,
                CreatedAt TEXT NOT NULL, UpdatedAt TEXT NULL, IsActive INTEGER NOT NULL, IsDeleted INTEGER NOT NULL);
            CREATE UNIQUE INDEX IF NOT EXISTS IX_FormDrafts_ScopeKey ON FormDrafts(ScopeKey);
            CREATE TABLE IF NOT EXISTS FormDraftArchives (
                Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, ScopeKey TEXT NOT NULL, Revision INTEGER NOT NULL,
                PayloadJson TEXT NOT NULL, RequestId TEXT NULL, Reason TEXT NOT NULL,
                CreatedAt TEXT NOT NULL, UpdatedAt TEXT NULL, IsActive INTEGER NOT NULL, IsDeleted INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS IX_FormDraftArchives_ScopeKey ON FormDraftArchives(ScopeKey);
            CREATE TABLE IF NOT EXISTS StockReceiptBatches (
                Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, ReferenceNumber TEXT NOT NULL,
                TotalCost TEXT NOT NULL, TotalQuantity TEXT NOT NULL, LineCount INTEGER NOT NULL,
                CreatedAt TEXT NOT NULL, UpdatedAt TEXT NULL, IsActive INTEGER NOT NULL, IsDeleted INTEGER NOT NULL);
            """);
        await EnsureColumnAsync(context, "Products", "VatRate", "TEXT NOT NULL DEFAULT '1.0'");
        await EnsureColumnAsync(context, "Products", "ShelfLifeDays", "INTEGER NULL");
        await EnsureColumnAsync(context, "Products", "Ingredients", "TEXT NULL");
        await EnsureColumnAsync(context, "SaleItems", "VatRate", "TEXT NOT NULL DEFAULT '0.0'");
        await EnsureColumnAsync(context, "SaleItems", "VatAmount", "TEXT NOT NULL DEFAULT '0.0'");
        await EnsureColumnAsync(context, "SaleItems", "CostPrice", "TEXT NOT NULL DEFAULT '0.0'");
        await EnsureColumnAsync(context, "SaleItems", "CostAmount", "TEXT NOT NULL DEFAULT '0.0'");
        await EnsureColumnAsync(context, "SaleItems", "RefundedQuantity", "TEXT NOT NULL DEFAULT '0.0'");
        await EnsureColumnAsync(context, "SaleItems", "RefundedAmount", "TEXT NOT NULL DEFAULT '0.0'");
        await EnsureColumnAsync(context, "Sales", "RefundedAmount", "TEXT NOT NULL DEFAULT '0.0'");
        await EnsureColumnAsync(context, "Sales", "CancelledAt", "TEXT NULL");
        await EnsureColumnAsync(context, "Sales", "CancelReason", "TEXT NULL");
        await EnsureColumnAsync(context, "Sales", "ClientRequestId", "TEXT NULL");
        await EnsureColumnAsync(context, "Sales", "RequestFingerprint", "TEXT NULL");
        await context.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS IX_Sales_ClientRequestId ON Sales (ClientRequestId) WHERE ClientRequestId IS NOT NULL;");
        await EnsureColumnAsync(context, "Users", "LastLoginAt", "TEXT NULL");

        await RebuildPaymentsIfNeededAsync(context);

        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "CustomerTransactions" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_CustomerTransactions" PRIMARY KEY AUTOINCREMENT,
                "CustomerId" INTEGER NOT NULL,
                "SaleId" INTEGER NULL,
                "PaymentId" INTEGER NULL,
                "Type" INTEGER NOT NULL,
                "Amount" TEXT NOT NULL,
                "TransactionDate" TEXT NOT NULL,
                "Description" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "IsDeleted" INTEGER NOT NULL,
                CONSTRAINT "FK_CustomerTransactions_Customers_CustomerId" FOREIGN KEY ("CustomerId") REFERENCES "Customers" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_CustomerTransactions_Sales_SaleId" FOREIGN KEY ("SaleId") REFERENCES "Sales" ("Id") ON DELETE SET NULL,
                CONSTRAINT "FK_CustomerTransactions_Payments_PaymentId" FOREIGN KEY ("PaymentId") REFERENCES "Payments" ("Id") ON DELETE SET NULL
            );
            """);

        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "AppSettings" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_AppSettings" PRIMARY KEY AUTOINCREMENT,
                "Key" TEXT NOT NULL,
                "Value" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "IsDeleted" INTEGER NOT NULL
            );
            """);

        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "AuditLogs" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_AuditLogs" PRIMARY KEY AUTOINCREMENT,
                "Username" TEXT NOT NULL,
                "UserRole" TEXT NOT NULL,
                "ActionName" TEXT NOT NULL,
                "EntityType" TEXT NOT NULL,
                "EntityId" INTEGER NULL,
                "Description" TEXT NOT NULL,
                "Amount" TEXT NULL,
                "MachineName" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "IsDeleted" INTEGER NOT NULL
            );
            """);

        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_AuditLogs_CreatedAt\" ON \"AuditLogs\" (\"CreatedAt\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_AuditLogs_ActionName\" ON \"AuditLogs\" (\"ActionName\");");

        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "CashRegisterSessions" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_CashRegisterSessions" PRIMARY KEY AUTOINCREMENT,
                "OpenedAt" TEXT NOT NULL,
                "OpenedBy" TEXT NOT NULL,
                "OpeningBalance" TEXT NOT NULL,
                "ClosedAt" TEXT NULL,
                "ClosedBy" TEXT NULL,
                "ExpectedCash" TEXT NULL,
                "CountedCash" TEXT NULL,
                "Difference" TEXT NULL,
                "Notes" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "IsDeleted" INTEGER NOT NULL
            );
            """);

        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_CashRegisterSessions_OpenedAt\" ON \"CashRegisterSessions\" (\"OpenedAt\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_CashRegisterSessions_Open\" " +
            "ON \"CashRegisterSessions\" ((\"ClosedAt\" IS NULL)) " +
            "WHERE \"ClosedAt\" IS NULL AND \"IsDeleted\" = 0;");

        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "CarcassBatches" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_CarcassBatches" PRIMARY KEY AUTOINCREMENT,
                "BatchNumber" TEXT NOT NULL,
                "EntryDate" TEXT NOT NULL,
                "CarcassType" TEXT NOT NULL,
                "SupplierName" TEXT NULL,
                "GrossWeight" TEXT NOT NULL,
                "PurchasePricePerKg" TEXT NOT NULL,
                "TotalCost" TEXT NOT NULL,
                "Notes" TEXT NULL,
                "IsCancelled" INTEGER NOT NULL DEFAULT 0,
                "CancelledAt" TEXT NULL,
                "CancelReason" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "IsDeleted" INTEGER NOT NULL
            );
            """);

        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "CarcassCuts" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_CarcassCuts" PRIMARY KEY AUTOINCREMENT,
                "CarcassBatchId" INTEGER NOT NULL,
                "ProductId" INTEGER NOT NULL,
                "ProductName" TEXT NOT NULL,
                "Weight" TEXT NOT NULL,
                "CostPerKg" TEXT NOT NULL,
                "TotalCost" TEXT NOT NULL,
                "PreviousPurchasePrice" TEXT NOT NULL,
                "PreviousStock" TEXT NOT NULL,
                "Notes" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "IsDeleted" INTEGER NOT NULL,
                CONSTRAINT "FK_CarcassCuts_CarcassBatches_CarcassBatchId" FOREIGN KEY ("CarcassBatchId") REFERENCES "CarcassBatches" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_CarcassCuts_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES "Products" ("Id") ON DELETE RESTRICT
            );
            """);

        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "FinanceTransactions" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_FinanceTransactions" PRIMARY KEY AUTOINCREMENT,
                "Type" INTEGER NOT NULL,
                "AccountType" INTEGER NOT NULL,
                "Category" TEXT NOT NULL,
                "Amount" TEXT NOT NULL,
                "TransactionDate" TEXT NOT NULL,
                "Description" TEXT NULL,
                "DocumentNumber" TEXT NULL,
                "IncludeInProfit" INTEGER NOT NULL DEFAULT 1,
                "UserId" INTEGER NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "IsDeleted" INTEGER NOT NULL,
                CONSTRAINT "FK_FinanceTransactions_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE SET NULL
            );
            """);

        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "Suppliers" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_Suppliers" PRIMARY KEY AUTOINCREMENT,
                "Name" TEXT NOT NULL,
                "ContactName" TEXT NULL,
                "Phone" TEXT NULL,
                "Email" TEXT NULL,
                "Address" TEXT NULL,
                "TaxNumber" TEXT NULL,
                "TaxOffice" TEXT NULL,
                "Notes" TEXT NULL,
                "TotalDebt" TEXT NOT NULL DEFAULT '0.0',
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "IsDeleted" INTEGER NOT NULL
            );
            """);

        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "PurchaseInvoices" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_PurchaseInvoices" PRIMARY KEY AUTOINCREMENT,
                "InvoiceNumber" TEXT NOT NULL,
                "SupplierId" INTEGER NOT NULL,
                "InvoiceDate" TEXT NOT NULL,
                "Subtotal" TEXT NOT NULL,
                "VatAmount" TEXT NOT NULL,
                "TotalAmount" TEXT NOT NULL,
                "PaidAmount" TEXT NOT NULL,
                "PaymentMethod" INTEGER NULL,
                "Status" INTEGER NOT NULL,
                "Notes" TEXT NULL,
                "CancelledAt" TEXT NULL,
                "CancelReason" TEXT NULL,
                "UserId" INTEGER NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "IsDeleted" INTEGER NOT NULL,
                CONSTRAINT "FK_PurchaseInvoices_Suppliers_SupplierId" FOREIGN KEY ("SupplierId") REFERENCES "Suppliers" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_PurchaseInvoices_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE SET NULL
            );
            """);

        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "PurchaseInvoiceItems" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_PurchaseInvoiceItems" PRIMARY KEY AUTOINCREMENT,
                "PurchaseInvoiceId" INTEGER NOT NULL,
                "ProductId" INTEGER NOT NULL,
                "ProductNameSnapshot" TEXT NOT NULL,
                "Unit" TEXT NOT NULL,
                "Quantity" TEXT NOT NULL,
                "UnitCost" TEXT NOT NULL,
                "VatRate" TEXT NOT NULL,
                "NetAmount" TEXT NOT NULL,
                "VatAmount" TEXT NOT NULL,
                "TotalAmount" TEXT NOT NULL,
                "PreviousStock" TEXT NOT NULL,
                "PreviousPurchasePrice" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "IsDeleted" INTEGER NOT NULL,
                CONSTRAINT "FK_PurchaseInvoiceItems_PurchaseInvoices_PurchaseInvoiceId" FOREIGN KEY ("PurchaseInvoiceId") REFERENCES "PurchaseInvoices" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_PurchaseInvoiceItems_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES "Products" ("Id") ON DELETE RESTRICT
            );
            """);

        await context.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "SupplierTransactions" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_SupplierTransactions" PRIMARY KEY AUTOINCREMENT,
                "SupplierId" INTEGER NOT NULL,
                "PurchaseInvoiceId" INTEGER NULL,
                "Type" INTEGER NOT NULL,
                "Amount" TEXT NOT NULL,
                "TransactionDate" TEXT NOT NULL,
                "PaymentMethod" INTEGER NULL,
                "Description" TEXT NULL,
                "UserId" INTEGER NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "IsDeleted" INTEGER NOT NULL,
                CONSTRAINT "FK_SupplierTransactions_Suppliers_SupplierId" FOREIGN KEY ("SupplierId") REFERENCES "Suppliers" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_SupplierTransactions_PurchaseInvoices_PurchaseInvoiceId" FOREIGN KEY ("PurchaseInvoiceId") REFERENCES "PurchaseInvoices" ("Id") ON DELETE SET NULL,
                CONSTRAINT "FK_SupplierTransactions_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE SET NULL
            );
            """);

        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_CustomerTransactions_CustomerId\" ON \"CustomerTransactions\" (\"CustomerId\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_CustomerTransactions_TransactionDate\" ON \"CustomerTransactions\" (\"TransactionDate\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_CustomerTransactions_SaleId\" ON \"CustomerTransactions\" (\"SaleId\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_CustomerTransactions_PaymentId\" ON \"CustomerTransactions\" (\"PaymentId\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_AppSettings_Key\" ON \"AppSettings\" (\"Key\") WHERE \"IsDeleted\" = 0;");
        foreach (var table in new[] { "PurchaseInvoiceItems", "CarcassBatches" })
        {
            await EnsureColumnAsync(context, table, "LotNumber", "TEXT NULL");
            await EnsureColumnAsync(context, table, "ProductionDate", "TEXT NULL");
            await EnsureColumnAsync(context, table, "ExpiresOn", "TEXT NULL");
        }
        await EnsureColumnAsync(context, "CarcassBatches", "PurchaseInvoiceItemId", "INTEGER NULL REFERENCES PurchaseInvoiceItems(Id) ON DELETE RESTRICT");
        await EnsureColumnAsync(context, "CarcassBatches", "SourceProductId", "INTEGER NULL REFERENCES Products(Id) ON DELETE RESTRICT");
        await EnsureColumnAsync(context, "CarcassBatches", "SourceProductName", "TEXT NULL");
        await EnsureColumnAsync(context, "CarcassBatches", "SourceInvoiceNumber", "TEXT NULL");
        await context.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_CarcassBatches_PurchaseInvoiceItemId ON CarcassBatches (PurchaseInvoiceItemId);");
        await context.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_CarcassBatches_SourceProductId ON CarcassBatches (SourceProductId);");

        await context.Database.ExecuteSqlRawAsync(
            "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_CarcassBatches_BatchNumber\" ON \"CarcassBatches\" (\"BatchNumber\") WHERE \"IsDeleted\" = 0;");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_CarcassBatches_EntryDate\" ON \"CarcassBatches\" (\"EntryDate\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_CarcassCuts_CarcassBatchId\" ON \"CarcassCuts\" (\"CarcassBatchId\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_CarcassCuts_ProductId\" ON \"CarcassCuts\" (\"ProductId\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_FinanceTransactions_TransactionDate\" ON \"FinanceTransactions\" (\"TransactionDate\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_FinanceTransactions_AccountType\" ON \"FinanceTransactions\" (\"AccountType\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_FinanceTransactions_Type\" ON \"FinanceTransactions\" (\"Type\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_FinanceTransactions_UserId\" ON \"FinanceTransactions\" (\"UserId\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_Suppliers_Name\" ON \"Suppliers\" (\"Name\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_PurchaseInvoices_SupplierId_InvoiceNumber\" ON \"PurchaseInvoices\" (\"SupplierId\", \"InvoiceNumber\") WHERE \"IsDeleted\" = 0;");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_PurchaseInvoices_InvoiceDate\" ON \"PurchaseInvoices\" (\"InvoiceDate\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_PurchaseInvoices_Status\" ON \"PurchaseInvoices\" (\"Status\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_PurchaseInvoiceItems_PurchaseInvoiceId\" ON \"PurchaseInvoiceItems\" (\"PurchaseInvoiceId\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_PurchaseInvoiceItems_ProductId\" ON \"PurchaseInvoiceItems\" (\"ProductId\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_SupplierTransactions_SupplierId\" ON \"SupplierTransactions\" (\"SupplierId\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_SupplierTransactions_TransactionDate\" ON \"SupplierTransactions\" (\"TransactionDate\");");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_SupplierTransactions_PurchaseInvoiceId\" ON \"SupplierTransactions\" (\"PurchaseInvoiceId\");");

        await RecreateFilteredUniqueIndexAsync(
            context, "Products", "IX_Products_Barcode", "\"Barcode\"");
        await RecreateFilteredUniqueIndexAsync(
            context, "Products", "IX_Products_ProductCode", "\"ProductCode\"");
        await RecreateFilteredUniqueIndexAsync(
            context, "Sales", "IX_Sales_SaleNumber", "\"SaleNumber\"");
        await RecreateFilteredUniqueIndexAsync(
            context, "Users", "IX_Users_Username", "\"Username\"");
    }

    // Tablo, kolon ve indeks adları uygulama içi sabitlerdir; bu metotlarda kullanıcı girdisi SQL'e eklenmez.
#pragma warning disable EF1002
    private static async Task RebuildPaymentsIfNeededAsync(AppDbContext context)
    {
        var columns = await GetColumnsAsync(context, "Payments");
        if (columns.Count == 0)
        {
            return;
        }

        var saleId = columns.FirstOrDefault(c => c.Name == "SaleId");
        var needsRebuild = saleId == null ||
                           !saleId.IsNullable ||
                           columns.All(c => c.Name != "CustomerId") ||
                           columns.All(c => c.Name != "IsRefund");

        if (!needsRebuild)
        {
            return;
        }

        await context.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF;");
        try
        {
            await context.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS \"Payments_new\";");
            await context.Database.ExecuteSqlRawAsync("""
                CREATE TABLE "Payments_new" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_Payments" PRIMARY KEY AUTOINCREMENT,
                    "SaleId" INTEGER NULL,
                    "CustomerId" INTEGER NULL,
                    "Amount" TEXT NOT NULL,
                    "Method" INTEGER NOT NULL,
                    "PaymentDate" TEXT NOT NULL,
                    "IsRefund" INTEGER NOT NULL DEFAULT 0,
                    "Notes" TEXT NULL,
                    "CreatedAt" TEXT NOT NULL,
                    "UpdatedAt" TEXT NULL,
                    "IsActive" INTEGER NOT NULL,
                    "IsDeleted" INTEGER NOT NULL,
                    CONSTRAINT "FK_Payments_Sales_SaleId" FOREIGN KEY ("SaleId") REFERENCES "Sales" ("Id") ON DELETE SET NULL,
                    CONSTRAINT "FK_Payments_Customers_CustomerId" FOREIGN KEY ("CustomerId") REFERENCES "Customers" ("Id") ON DELETE SET NULL
                );
                """);

            var hasCustomerId = columns.Any(c => c.Name == "CustomerId");
            var hasIsRefund = columns.Any(c => c.Name == "IsRefund");
            var customerSelect = hasCustomerId ? "\"CustomerId\"" : "NULL";
            var refundSelect = hasIsRefund ? "\"IsRefund\"" : "0";

            await context.Database.ExecuteSqlRawAsync($"""
                INSERT INTO "Payments_new"
                    ("Id", "SaleId", "CustomerId", "Amount", "Method", "PaymentDate", "IsRefund", "Notes", "CreatedAt", "UpdatedAt", "IsActive", "IsDeleted")
                SELECT "Id", "SaleId", {customerSelect}, "Amount", "Method", "PaymentDate", {refundSelect}, "Notes", "CreatedAt", "UpdatedAt", "IsActive", "IsDeleted"
                FROM "Payments";
                """);

            await context.Database.ExecuteSqlRawAsync("DROP TABLE \"Payments\";");
            await context.Database.ExecuteSqlRawAsync("ALTER TABLE \"Payments_new\" RENAME TO \"Payments\";");
            await context.Database.ExecuteSqlRawAsync(
                "CREATE INDEX IF NOT EXISTS \"IX_Payments_SaleId\" ON \"Payments\" (\"SaleId\");");
            await context.Database.ExecuteSqlRawAsync(
                "CREATE INDEX IF NOT EXISTS \"IX_Payments_CustomerId\" ON \"Payments\" (\"CustomerId\");");
        }
        finally
        {
            await context.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;");
        }
    }

    private static async Task RecreateFilteredUniqueIndexAsync(
        AppDbContext context,
        string table,
        string indexName,
        string columnSql)
    {
        var duplicateCount = await ScalarAsync(
            context,
            $"SELECT COUNT(*) FROM (SELECT {columnSql} FROM \"{table}\" WHERE \"IsDeleted\" = 0 GROUP BY {columnSql} HAVING COUNT(*) > 1);");

        if (duplicateCount > 0)
        {
            await WriteMigrationWarningAsync(
                $"{table}.{columnSql} alanında yinelenen kayıtlar olduğu için filtreli tekil indeks oluşturulamadı.");
            return;
        }

        await context.Database.ExecuteSqlRawAsync($"DROP INDEX IF EXISTS \"{indexName}\";");
        await context.Database.ExecuteSqlRawAsync(
            $"CREATE UNIQUE INDEX \"{indexName}\" ON \"{table}\" ({columnSql}) WHERE \"IsDeleted\" = 0;");
    }

    private static async Task EnsureColumnAsync(
        AppDbContext context,
        string table,
        string column,
        string definition)
    {
        var columns = await GetColumnsAsync(context, table);
        if (columns.Any(c => string.Equals(c.Name, column, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        await context.Database.ExecuteSqlRawAsync($"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {definition};");
    }
#pragma warning restore EF1002

    private static async Task<List<ColumnInfo>> GetColumnsAsync(AppDbContext context, string table)
    {
        var result = new List<ColumnInfo>();
        var connection = context.Database.GetDbConnection();
        var wasOpen = connection.State == ConnectionState.Open;
        if (!wasOpen)
        {
            await connection.OpenAsync();
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA table_info(\"{table}\");";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                result.Add(new ColumnInfo(
                    reader.GetString(1),
                    reader.GetInt32(3) == 0));
            }
        }
        finally
        {
            if (!wasOpen)
            {
                await connection.CloseAsync();
            }
        }

        return result;
    }

    private static async Task<long> ScalarAsync(AppDbContext context, string sql)
    {
        var connection = context.Database.GetDbConnection();
        var wasOpen = connection.State == ConnectionState.Open;
        if (!wasOpen)
        {
            await connection.OpenAsync();
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            var value = await command.ExecuteScalarAsync();
            return Convert.ToInt64(value);
        }
        finally
        {
            if (!wasOpen)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static async Task SeedAsync(AppDbContext context)
    {
        // Kullanıcı hesapları bilerek oluşturulmaz. İlk yönetici, kurulumdan
        // sonraki ilk açılışta kullanıcının belirlediği parolayla oluşturulur.

        if (!await context.Categories.AnyAsync())
        {
            var categories = new[]
            {
                new Category { Name = "Et / Karkas", IsActive = true },
                new Category { Name = "Kıyma", IsActive = true },
                new Category { Name = "Sosis / Sucuk", IsActive = true },
                new Category { Name = "Tavuk", IsActive = true },
                new Category { Name = "Balık", IsActive = true },
                new Category { Name = "Diğer", IsActive = true }
            };
            context.Categories.AddRange(categories);
            await context.SaveChangesAsync();
        }

        await EnsureSettingAsync(context, "CompanyName", "KasapPOS");
        await EnsureSettingAsync(context, "CompanyAddress", "");
        await EnsureSettingAsync(context, "CompanyPhone", "");
        await EnsureSettingAsync(context, "ReceiptFooter", "Bizi tercih ettiğiniz için teşekkürler.");
        await EnsureSettingAsync(context, "AutoPrintReceipt", "false");
        await EnsureSettingAsync(context, "ReceiptPrinterName", "");
        await EnsureSettingAsync(context, "ScaleBarcodePrefix", "2");
        await EnsureSettingAsync(context, "ScaleBarcodeFormat", "{PLU:6}{WEIGHT:5}");
        await EnsureSettingAsync(context, "ScaleWeightUnit", "g");
        await EnsureSettingAsync(context, "LabelWidthMm", "50");
        await EnsureSettingAsync(context, "LabelHeightMm", "30");
        await EnsureSettingAsync(context, "LabelPrinterName", "");
        await EnsureSettingAsync(context, "AutoBackupEnabled", "true");
        await EnsureSettingAsync(context, "BackupRetentionCount", "30");
        await EnsureSettingAsync(context, "BackupSecondaryPath", "");
        await EnsureSettingAsync(context, "CashierDiscountLimitPercent", "10");
        await context.SaveChangesAsync();
    }

    private static async Task EnsureSettingAsync(AppDbContext context, string key, string? value)
    {
        var exists = await context.AppSettings.AnyAsync(s => s.Key == key && !s.IsDeleted);
        if (!exists)
        {
            context.AppSettings.Add(new AppSetting { Key = key, Value = value, IsActive = true });
        }
    }

    private static async Task WriteMigrationWarningAsync(string message)
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KasapPOS");
            Directory.CreateDirectory(directory);
            await File.AppendAllTextAsync(
                Path.Combine(directory, "migration.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // Uyarı yazılamazsa başlatmayı engelleme.
        }
    }

    private sealed record ColumnInfo(string Name, bool IsNullable);
}
