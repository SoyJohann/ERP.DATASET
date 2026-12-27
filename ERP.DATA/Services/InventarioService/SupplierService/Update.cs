using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Responses;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.Inventario.ProveedorService;

public partial class SupplierService
{
    public async Task<ProveedorDetailDto?> UpdateProveedor(
        UpdateProveedorRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!request.ParametersAreValid(out var validationError))
            throw new ArgumentException(validationError, nameof(request));

        var proveedor = await context.Supplier
            .FirstOrDefaultAsync(p => p.Id == request.Id, cancellationToken);

        if (proveedor is null)
            return null;

        var user = await userManager.GetUserAuthenticate();
        if (user.IsFailure)
            throw new UnauthorizedAccessException(user.Error.Message);

        proveedor.Name = request.Nombre.Trim();
        proveedor.Nit = Limpiar(request.Nit);
        proveedor.Address = Limpiar(request.Direccion);
        proveedor.Phone = Limpiar(request.Telefono);
        proveedor.Email = Limpiar(request.Email);
        proveedor.IsActive = request.Activo;
        proveedor.UpdatedAt = DateTime.UtcNow;
        proveedor.UpdatedBy = user.Value.Id;

        await context.SaveChangesAsync(cancellationToken);
        return ToDetailDto(proveedor);
    }
}
