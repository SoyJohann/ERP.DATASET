using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Responses;
using ERP.TRAN.CrossLayers.Core.Utilities.Pagination;

namespace ERP.TRAN.CrossLayers.Core.Interfaces.InventarioServices.ISupplier;

public interface ISupplierService
{
    Task<ProveedorDetailDto> AddProveedorAsync(CreateProveedorRequest request, CancellationToken cancellationToken = default);
    Task<bool> DeleteProveedorById(DeleteProveedorByIdRequest request, CancellationToken cancellationToken = default);
    Task<ProveedorDetailDto?> UpdateProveedor(UpdateProveedorRequest request, CancellationToken cancellationToken = default);
    Task<ProveedorDetailDto?> GetProveedorById(GetProveedorByIdRequest request, CancellationToken cancellationToken = default);
    Task<PagedList<ProveedorSummaryDto>> ListAsync(ListProveedorRequest request, CancellationToken cancellationToken = default);
}
