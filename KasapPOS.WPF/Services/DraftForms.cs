using KasapPOS.WPF.ViewModels;
namespace KasapPOS.WPF.Services;

// Explicit allowlists: a stored JSON document never chooses arbitrary CLR types or setters.
public static class DraftForms
{
    public static string[] AllowedScopes(string kind) => kind switch
    {
        "sale" => ["Sale"], "customer" => ["Customer.Tahsilat", "Customer.AlacakOdeme"],
        "supplier" => ["Supplier.Payment"], "invoice" => ["PurchaseInvoice"], "carcass" => ["CarcassBatch"],
        "disposal" => ["Lot.Disposal"], "stock" => ["StockReceipt"], _ => []
    };
    public static DraftSpec Spec(string kind) => kind switch
    {
        "sale" => new(kind, ["BarcodeInput", "QuantityText", "DiscountText", "CashReceivedText", "MixedCashText", "MixedCardText", "MixedCashReceivedText", "SelectedPaymentMethod"],
            new() { ["SelectedCustomer"] = new("Customers") },
            new() { ["Cart"] = new(typeof(CartItem), "CartItem_PropertyChanged", ["ProductId", "UnitPrice", "UnitType", "VatRate", "Quantity"]) }, ["RecalculateTotals"]),
        "customer" => new(kind, ["PaymentAmountText", "SelectedPaymentMethod"], new() { ["SelectedCustomer"] = new("Customers") }, new(), []),
        "supplier" => new(kind, ["PaymentAmountText", "SelectedPaymentMethod"], new() { ["SelectedSupplier"] = new("Suppliers") }, new(), []),
        "invoice" => new(kind, ["InvoiceNumberText", "InvoiceDate", "NotesText", "PaidAmountText", "SelectedPaymentMethod"],
            new() { ["SelectedSupplier"] = new("Suppliers") }, new() { ["Lines"] = new(typeof(PurchaseInvoiceLineRow), "Line_PropertyChanged",
                ["ProductId", "QuantityText", "UnitCostText", "VatRate", "LotNumberText", "ProductionDate", "ExpiresOn", "ProductionDateText", "ExpiresOnText"]) }, ["RenumberLines", "OnTotalsChanged"]),
        "carcass" => new(kind, ["UseInvoiceSource", "BatchNumberText", "CarcassTypeText", "SupplierNameText", "EntryDate", "GrossWeightText", "PurchasePricePerKgText", "NotesText", "LotNumberText", "ProductionDate", "ExpiresOn", "ProductionDateText", "ExpiresOnText"],
            new() { ["SelectedSource"] = new("Sources", "PurchaseInvoiceItemId") }, new() { ["Cuts"] = new(typeof(CarcassCutRow), "Cut_PropertyChanged", ["ProductId", "WeightText"]) }, ["OnTotalsChanged"]),
        "stock" => new(kind, ["InvoiceNumberText", "NotesText"], new(), new() { ["Lines"] = new(typeof(StockEntryLineRow), "Line_PropertyChanged",
            ["ProductId", "QuantityText", "UnitCostText", "LotNumberText", "ProductionDate", "ExpiresOn", "ProductionDateText", "ExpiresOnText"]) }, ["OnTotalsChanged"]),
        "disposal" => new(kind, ["ReasonText", "DisposalQuantityText"], new() { ["SelectedLot"] = new("Lots") }, new(), []),
        _ => throw new ArgumentException("Bilinmeyen taslak formu.")
    };
}
