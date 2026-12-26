namespace ERP.TRAN.CrossLayers.API.Inventario.Recepcion.Requests;

public class CreateRecepcionRequest
{
    public int OrdenCompraId { get; set; }
    public int BodegaId { get; set; }
    public string? GuiaRemisionProveedor { get; set; }
    public string? Observaciones { get; set; }
    public List<DetalleRecepcionRequest> Detalles { get; set; } = new();
}

public class DetalleRecepcionRequest
{
    public int DetalleOrdenCompraId { get; set; }
    public int ProductoVarianteId { get; set; }
    public decimal CantidadEsperada { get; set; }
    public decimal CantidadRecibida { get; set; }
    public string? ObservacionItem { get; set; }

    /// <summary>
    /// Seriales/IMEI de las unidades recibidas. Obligatorio cuando la variante requiere serial.
    /// </summary>
    public List<string> Seriales { get; set; } = new();

    public string? Lote { get; set; }
    public DateTime? FechaVencimiento { get; set; }
    public string? UbicacionFisica { get; set; }
}
