using ERP.DATA.Repositories;
using ERP.DATA.Services.UserService;
using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Responses;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using ERP.TRAN.CrossLayers.Core.Interfaces.InventarioServices.ISupplier;
using Microsoft.Extensions.Logging;

namespace ERP.DATA.Services.Inventario.ProveedorService;

/// <summary>
/// Servicio de gestión de proveedores.
/// </summary>
public partial class SupplierService(
    ILogger<SupplierService> logger,
    MainDataContext context,
    UserManager userManager) : ISupplierService
{
    private readonly ILogger<SupplierService> _logger = logger;

    private static string? Limpiar(string? valor) =>
        string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();

    private static ProveedorDetailDto ToDetailDto(Proveedor proveedor) => new(
        proveedor.Id,
        proveedor.Name,
        proveedor.Nit,
        proveedor.Address,
        proveedor.CreatedAt,
        proveedor.UpdatedAt,
        proveedor.Phone,
        proveedor.IsActive,
        proveedor.Email);
}
