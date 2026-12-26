using System.ComponentModel.DataAnnotations;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.QualityReviews;
using ERP.TRAN.CrossLayers.Core.Agreggates.Traceability;

namespace ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Compras.Recepciones;

public enum UnidadRecepcionCompraEstado
{
    [Display(Name = "Pendiente de calidad")]
    PendienteCalidad = 0,

    [Display(Name = "Aprobada")]
    Aprobada = 1,

    [Display(Name = "Rechazada")]
    Rechazada = 2
}

/// <summary>
/// Unidad física (serial/IMEI) recibida del proveedor y pendiente de control de calidad.
/// No hace parte del inventario disponible hasta que se aprueba en calidad.
/// </summary>
public class UnidadRecepcionCompra : EntityWithtraceability
{
    public int RecepcionCompraId { get; set; }
    public RecepcionCompra RecepcionCompra { get; set; } = null!;

    public int DetalleRecepcionCompraId { get; set; }
    public DetalleRecepcionCompra DetalleRecepcionCompra { get; set; } = null!;

    public int DetalleOrdenCompraId { get; set; }
    public DetalleOrdenCompra DetalleOrdenCompra { get; set; } = null!;

    public int ProductoVarianteId { get; set; }
    public ProductoVariante ProductoVariante { get; set; } = null!;

    public string SerialNumber { get; set; } = null!;
    public string? Lote { get; set; }
    public DateTime? FechaVencimiento { get; set; }
    public string? UbicacionFisica { get; set; }

    public UnidadRecepcionCompraEstado Estado { get; set; } = UnidadRecepcionCompraEstado.PendienteCalidad;

    public int? QualityReviewId { get; set; }
    public QualityReview? QualityReview { get; set; }

    public string? MotivoRechazo { get; set; }

    public int? UnidadProductoId { get; set; }
    public UnidadProducto? UnidadProducto { get; set; }
}
