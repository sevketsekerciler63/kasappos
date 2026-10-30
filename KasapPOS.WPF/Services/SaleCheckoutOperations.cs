using KasapPOS.Core;

namespace KasapPOS.WPF.Services;

// Database, settings and printer boundaries are separate: a printer failure is not a failed sale.
public class SaleCheckoutOperations
{
    public virtual Task<Sale> SaveAsync(Sale sale) => ServiceLocator.RunAsync(uow =>
        ServiceLocator.CreateSaleService(uow).CreateSaleAsync(sale));

    public virtual Task<Sale?> FindAsync(string requestId) => ServiceLocator.RunAsync(uow =>
        uow.Sales.FindAsync(s => s.ClientRequestId == requestId, s => s.Items, s => s.Payments));

    public virtual Task<bool> ReadAutoPrintAsync() => ServiceLocator.RunAsync(uow =>
        ServiceLocator.CreateSettingsService(uow).GetBoolAsync("AutoPrintReceipt", false));

    public virtual Task PrintAsync(int saleId, bool showDialog) => ServiceLocator.RunAsync(async uow =>
    {
        var sale = await ServiceLocator.CreateSaleService(uow).GetSaleByIdAsync(saleId)
            ?? throw new InvalidOperationException("Satış kaydı bulunamadı.");
        await ServiceLocator.CreateReceiptService(uow).PrintSaleReceiptAsync(sale, showDialog);
    });
}
