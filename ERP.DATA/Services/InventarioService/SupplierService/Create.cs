using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Responses;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;

namespace ERP.DATA.Services.Inventario.ProveedorService;

public partial class SupplierService
{
    public async Task<ProveedorDetailDto> AddProveedorAsync(
        CreateProveedorRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!request.ParametersAreValid(out var validationError))
            throw new ArgumentException(validationError, nameof(request));

        var user = await userManager.GetUserAuthenticate();
        if (user.IsFailure)
            throw new UnauthorizedAccessException(user.Error.Message);

        var proveedor = new Proveedor
        {
            Name = request.Nombre.Trim(),
            Nit = Limpiar(request.Nit),
            Address = Limpiar(request.Direccion),
            Phone = Limpiar(request.Telefono),
            Email = Limpiar(request.Email),
            IsActive = request.Activo,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = user.Value.Id
        };

        context.Supplier.Add(proveedor);
        await context.SaveChangesAsync(cancellationToken);

        return ToDetailDto(proveedor);
    }
}
