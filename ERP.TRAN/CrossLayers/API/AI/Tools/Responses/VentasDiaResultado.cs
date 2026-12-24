namespace ERP.TRAN.CrossLayers.API.AI.Tools.Responses;

/// <summary>Resultado de la herramienta <c>ventas_del_dia</c>.</summary>
public sealed class VentasDiaResultado
{
    /// <summary>Fecha consultada en formato yyyy-MM-dd (hora local del negocio).</summary>
    public string Fecha { get; set; } = string.Empty;

    public string Moneda { get; set; } = "COP";

    public int CantidadVentas { get; set; }

    public decimal TotalVendido { get; set; }

    public decimal TicketPromedio { get; set; }

    public List<VentaMetodoPagoDto> PorMetodoPago { get; set; } = [];

    public List<ProductoVendidoDto> ProductosMasVendidos { get; set; } = [];

    /// <summary>Explicación cuando la fecha no es válida.</summary>
    public string? Mensaje { get; set; }
}

public sealed class VentaMetodoPagoDto
{
    public string Metodo { get; set; } = string.Empty;

    public decimal Total { get; set; }

    public int CantidadPagos { get; set; }
}

public sealed class ProductoVendidoDto
{
    public string Sku { get; set; } = string.Empty;

    public string Producto { get; set; } = string.Empty;

    public int Unidades { get; set; }

    public decimal Total { get; set; }
}
