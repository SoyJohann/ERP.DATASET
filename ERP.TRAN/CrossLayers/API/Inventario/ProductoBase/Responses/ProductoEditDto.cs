using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;

namespace ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Responses;

/// <summary>
/// Datos completos de un producto base para consulta y edición.
/// </summary>
public sealed record ProductoEditDto(
    int Id,
    string Codigo,
    string Nombre,
    string? Descripcion,
    decimal PrecioVenta,
    decimal CostoUnitario,
    decimal PorcentajeIVA,
    decimal PorcentajeICA,
    decimal ImpuestoEspecifico,
    decimal ArancelImportacion,
    bool ExentoIVA,
    bool GravadoICA,
    string? CodigoTributario,
    List<CategoryDto> Categorias,
    int? ProveedorId,
    int? MarcaId,
    string? MarcaNombre,
    string UnidadMedida,
    decimal Peso,
    decimal Volumen,
    string? Dimensiones,
    string? ImagenUrl,
    string? Notas,
    string? Tags,
    bool RequiereSerial,
    bool EsPerecedero,
    ProductoBaseStatus Estado,
    List<ProductoVarianteEditDto> Variantes
);

public sealed record ProductoVarianteEditDto(
    int Id,
    string SKU,
    string? CodigoBarras,
    string? Atributos,
    decimal? PrecioVenta,
    decimal? CostoUnitario,
    int Stock,
    int StockMinimo,
    bool Activo,
    string? CodigoProveedor = null
);
