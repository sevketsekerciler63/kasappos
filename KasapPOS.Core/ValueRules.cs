namespace KasapPOS.Core;

/// <summary>Rules shared by every entry point that writes money or stock.</summary>
public static class ValueRules
{
    public static void Money(decimal value, string field, bool allowZero = false)
    {
        if (value < 0 || (!allowZero && value == 0) || value != decimal.Round(value, 2))
            throw new ArgumentException($"{field} {(allowZero ? "negatif olamaz" : "sıfırdan büyük olmalıdır")} ve en fazla iki ondalık içermelidir.");
    }

    public static void Quantity(ProductUnit unit, decimal value, bool allowZero = false)
    {
        if (!Enum.IsDefined(unit) || value < 0 || (!allowZero && value == 0))
            throw new ArgumentException("Geçerli bir birim ve miktar girin.");
        if (value != decimal.Round(value, 4))
            throw new ArgumentException("Miktar en fazla dört ondalık içermelidir.");
        if (unit == ProductUnit.Adet && value != decimal.Truncate(value))
            throw new ArgumentException("Adet birimli ürünlerde miktar tam sayı olmalıdır.");
    }
}
