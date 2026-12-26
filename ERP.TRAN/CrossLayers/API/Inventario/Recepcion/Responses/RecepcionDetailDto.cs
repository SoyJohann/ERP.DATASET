namespace ERP.TRAN.CrossLayers.API.Inventario.Recepcion.Responses;

public record RecepcionDetailDto(
    int Id,
    int OrdenCompraId,
    int BodegaId,
    string BodegaNombre,
    string Status,
    string StatusDisplay,
    DateTime FechaRecepcion,
    string? GuiaRemisionProveedor,
    string? Observaciones,
    List<DetalleRecepcionDto> Detalles
);

public record DetalleRecepcionDto(
    int Id,
    int ProductoVarianteId,
    string? ProductoNombre,
    string? SKU,
    decimal CantidadEsperada,
    decimal CantidadRecibida,
    string? ObservacionItem,
    int DetalleOrdenCompraId = 0,
    string? Atributos = null,
    bool RequiereSerial = false,
    bool EsPerecedero = false,
    string? Lote = null,
    DateTime? FechaVencimiento = null,
    string? UbicacionFisica = null,
    List<UnidadRecepcionDto>? Unidades = null
);

public record UnidadRecepcionDto(
    int Id,
    string SerialNumber,
    string? Lote,
    DateTime? FechaVencimiento,
    string? UbicacionFisica,
    string Estado,
    string EstadoDisplay,
    string? MotivoRechazo,
    int? UnidadProductoId
);
