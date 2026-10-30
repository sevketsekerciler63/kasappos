namespace KasapPOS.Core;

public interface IBarcodeService
{
    string GenerateEan13(string prefix = "869");
    string CalculateCheckDigit(string first12Digits);
    string FormatBarcode(string barcode13);
    (string ProductCode, decimal? Weight, decimal? Price) ParseVariableWeightBarcode(string barcode);
    IReadOnlyList<VariableWeightBarcode> ParseVariableWeightBarcodes(string barcode);
    bool IsValidEan13(string barcode);
}

public class VariableWeightBarcode
{
    public string ProductCode { get; set; } = string.Empty;
    public decimal? Weight { get; set; }
    public decimal? Price { get; set; }
    public string FormatName { get; set; } = string.Empty;
}
