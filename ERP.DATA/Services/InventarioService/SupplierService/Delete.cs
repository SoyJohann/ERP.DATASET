using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Requests;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.Inventario.ProveedorService;

public partial class SupplierService
{
    public async Task<bool> DeleteProveedorById(
        DeleteProveedorByIdRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!request.ParametersAreValid(out var validationError))
            throw new ArgumentException(validationError, nameof(request));

        var proveedor = await context.Supplier
            .FirstOrDefaultAsync(p => p.Id == request.Id, cancellationToken);

        if (proveedor == null)
            return false;

        context.Supplier.Remove(proveedor);
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }
}
