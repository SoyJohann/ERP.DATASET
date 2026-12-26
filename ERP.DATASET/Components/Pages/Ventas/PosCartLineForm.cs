namespace ERP.DATASET.Components.Pages.Ventas;

public  sealed class PosCartLineForm
{
    public int ProductoVarianteId { get; set; }
    public string ProductName { get; set; } = "";
    public string ProductCode { get; set; } = "";
    public string? SerialNumber { get; set; }
    public bool RequiereSerial { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TaxRate { get; set; }
    public decimal Subtotal => UnitPrice * Quantity;
    public decimal TaxAmount => Math.Round(Subtotal * TaxRate, 2);
    public decimal LineTotal => Subtotal + TaxAmount;
}