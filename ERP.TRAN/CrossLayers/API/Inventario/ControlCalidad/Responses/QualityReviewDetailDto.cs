namespace ERP.TRAN.CrossLayers.API.Inventario.ControlCalidad.Responses;

public record QualityReviewDetailDto(
    int Id,
    int OrdenCompraId,
    int RecepcionId,
    string Status,
    string StatusDisplay,
    decimal TotalRecibido,
    decimal TotalAprobado,
    decimal TotalRechazado,
    string? ObservacionesGenerales,
    List<QualityReviewItemDto> Items
);

public record QualityReviewItemDto(
    int Id,
    int ProductoVarianteId,
    string? ProductoNombre,
    string? SKU,
    decimal CantidadRecibida,
    decimal CantidadAprobada,
    decimal CantidadRechazada,
    string? MotivoRechazo,
    int DetalleOrdenCompraId = 0,
    List<QualityReviewUnitDto>? Unidades = null
);

public record QualityReviewUnitDto(
    int UnidadRecepcionCompraId,
    string SerialNumber,
    string Estado,
    string EstadoDisplay,
    string? MotivoRechazo,
    int? UnidadProductoId
);
