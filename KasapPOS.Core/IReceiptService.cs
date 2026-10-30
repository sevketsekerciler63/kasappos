namespace KasapPOS.Core;

public interface IReceiptService
{
    Task PrintSaleReceiptAsync(int saleId, bool showPrintDialog = true);
    Task PrintSaleReceiptAsync(Sale sale, bool showPrintDialog = true);
}
