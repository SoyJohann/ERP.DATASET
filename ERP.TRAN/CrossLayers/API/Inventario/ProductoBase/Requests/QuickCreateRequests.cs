namespace ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Requests;

/// <summary>
/// Creación rápida de una variante sobre un producto base existente
/// (por ejemplo un color nuevo o una capacidad distinta).
/// </summary>
public sealed class CrearVarianteRapidaRequest
{
    public int ProductoBaseId { get; set; }
    public string Sku { get; set; } = null!;
    public string? Atributos { get; set; }
    public string? CodigoBarras { get; set; }
    public string? CodigoProveedor { get; set; }
    public decimal? PrecioVenta { get; set; }
    public decimal? CostoUnitario { get; set; }
    public bool Activo { get; set; } = true;
}

/// <summary>
/// Creación rápida de un producto base con su primera variante, con los datos mínimos
/// para poder comprarlo/venderlo; el resto se completa después en la edición de productos.
/// </summary>
public sealed class CrearProductoRapidoRequest
{
    public string Codigo { get; set; } = null!;
    public string Nombre { get; set; } = null!;
    public bool RequiereSerial { get; set; }
    public bool EsPerecedero { get; set; }
    public decimal PrecioVenta { get; set; }
    public decimal CostoUnitario { get; set; }
    public int? ProveedorId { get; set; }
    public int? MarcaId { get; set; }

    public string Sku { get; set; } = null!;
    public string? Atributos { get; set; }
    public string? CodigoBarras { get; set; }
    public string? CodigoProveedor { get; set; }
}
