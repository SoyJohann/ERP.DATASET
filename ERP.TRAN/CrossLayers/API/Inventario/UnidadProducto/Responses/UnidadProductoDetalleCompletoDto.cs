using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.UnidadProducto.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Enums;

namespace ERP.TRAN.CrossLayers.API.Inventario.UnidadProducto.Responses;

/// <summary>
/// Proyección completa de una unidad física para la consulta de detalle.
/// Incluye datos de la unidad, la variante, el producto base, la bodega y el stock.
/// </summary>
public sealed record UnidadProductoDetalleCompletoDto(
    // Unidad física
    int Id,
    string Serial,
    UnidadProductoStatus EstadoUnidad,
    string? Lote,
    DateTime? FechaVencimiento,
    string? UbicacionFisica,
    DateTime CreadoEn,
    DateTime? ActualizadoEn,

    // Variante / SKU
    int ProductoVarianteId,
    string SKU,
    string? CodigoBarras,
    string? Atributos,
    ProductoVarianteStatus EstadoVariante,
    decimal? PrecioVentaVariante,
    decimal? CostoUnitarioVariante,
    decimal PrecioVentaEfectivo,

    // Producto base
    int ProductoBaseId,
    string CodigoProducto,
    string NombreProducto,
    string? Descripcion,
    string? ImagenUrl,
    string? MarcaNombre,
    List<string> Categorias,
    List<string> Proveedores,
    ProductoBaseStatus EstadoProducto,
    decimal PrecioVentaBase,
    decimal CostoUnitarioBase,
    decimal PorcentajeIVA,
    decimal PorcentajeICA,
    decimal ImpuestoEspecifico,
    decimal ArancelImportacion,
    bool ExentoIVA,
    bool GravadoICA,
    string? CodigoTributario,
    string UnidadMedida,
    bool RequiereSerial,
    bool EsPerecedero,
    string? Tags,
    string? Notas,

    // Bodega y stock de la variante en esa bodega
    int BodegaId,
    string BodegaNombre,
    string? BodegaCodigo,
    string? BodegaUbicacion,
    string? TiendaNombre,
    int? StockActualBodega,
    int? StockReservadoBodega,
    int? StockMinimoBodega,

    // Venta asociada (si fue vendida)
    int? VentaId,
    string? VentaNumero,
    SaleStatus? VentaEstado,
    DateTime? VentaFecha
);
