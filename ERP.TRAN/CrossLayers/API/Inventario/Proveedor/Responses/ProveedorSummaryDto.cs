namespace ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Responses;

public record ProveedorSummaryDto
(
    int Id,
    string Nombre,
    string? Nit,
    string? Telefono,
    string? Email,
    string? Direccion,
    bool Activo,
    DateTime? FechaCreacion
);
