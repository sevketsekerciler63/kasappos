namespace KasapPOS.Core;

public enum ProductUnit
{
    Kilogram = 0,
    Adet = 1
}

public enum PaymentMethod
{
    Nakit = 0,
    Kart = 1,
    Veresiye = 2,
    Karma = 3
}

public enum SaleStatus
{
    Tamamlandi = 0,
    IptalEdildi = 1,
    IadeEdildi = 2,
    KismiIade = 3
}

public enum StockMovementType
{
    Giris = 0,
    Cikis = 1,
    Iade = 2,
    Duzeltme = 3
}

public enum UserRole
{
    Admin = 0,
    Kasiyer = 1
}

public enum CustomerTransactionType
{
    Borc = 0,
    Tahsilat = 1,
    Iade = 2,
    AlacakOdeme = 3,
    Duzeltme = 4
}

public enum FinanceAccountType
{
    Kasa = 0,
    Banka = 1
}

public enum FinanceTransactionType
{
    Gelir = 0,
    Gider = 1
}

public enum PurchaseInvoiceStatus
{
    Tamamlandi = 0,
    IptalEdildi = 1
}

public enum SupplierTransactionType
{
    Borc = 0,
    Odeme = 1,
    Iade = 2,
    Duzeltme = 3
}
