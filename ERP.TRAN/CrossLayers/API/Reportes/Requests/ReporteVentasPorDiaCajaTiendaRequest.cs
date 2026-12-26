namespace ERP.TRAN.CrossLayers.API.Reportes.Requests;

/// <summary>
/// Filtros del reporte de ventas y cierres de caja agrupado por día, tienda y caja.
/// </summary>
public sealed class ReporteVentasPorDiaCajaTiendaRequest
{
    public DateTime? FechaInicio { get; set; }
    public DateTime? FechaFin { get; set; }
    public int? StoreId { get; set; }
}
