namespace ERP.TRAN.CrossLayers.API.AI.Tools.Responses;

/// <summary>Resultado de la herramienta <c>consultar_stock</c>.</summary>
public sealed class StockSkuResultado
{
    public bool Encontrado { get; set; }

    public string Sku { get; set; } = string.Empty;

    public string? Producto { get; set; }

    /// <summary>Unidades físicas en todas las bodegas.</summary>
    public int FisicoTotal { get; set; }

    /// <summary>Unidades apartadas (carrito, tránsito, etc.).</summary>
    public int ReservadoTotal { get; set; }

    /// <summary>Físico menos reservado: lo realmente vendible.</summary>
    public int DisponibleTotal { get; set; }

    public List<StockBodegaDto> Bodegas { get; set; } = [];

    /// <summary>Explicación cuando el SKU no existe o la consulta no es válida.</summary>
    public string? Mensaje { get; set; }
}

/// <summary>Stock de una variante en una bodega concreta.</summary>
public sealed class StockBodegaDto
{
    public string Bodega { get; set; } = string.Empty;

    public int Fisico { get; set; }

    public int Reservado { get; set; }

    public int Disponible { get; set; }

    public int Minimo { get; set; }

    public bool BajoMinimo { get; set; }
}
