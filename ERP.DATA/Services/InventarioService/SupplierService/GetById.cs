using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Responses;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.Inventario.ProveedorService;

public partial class SupplierService
{
    public async Task<ProveedorDetailDto?> GetProveedorById(
        GetProveedorByIdRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!request.ParametersAreValid(out var validationError))
            throw new ArgumentException(validationError, nameof(request));

        var proveedor = await context.Supplier
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken);

        return proveedor is null ? null : ToDetailDto(proveedor);
    }
}
