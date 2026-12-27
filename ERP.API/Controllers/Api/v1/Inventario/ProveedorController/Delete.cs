namespace ERP.API.Controllers.Api.v1.Inventario.ProductoController;

using ERP.TRAN.CrossLayers.API.Inventario.Proveedor;
using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Requests;
using ERP.TRAN.CrossLayers.Core.Interfaces.InventarioServices.ISupplier;
using Microsoft.AspNetCore.Mvc;

public sealed class DeleteProveedorEndpoint(ISupplierService _proveedorService, ILogger<DeleteProveedorEndpoint> logger)
    : BaseDeleteEndpoint<DeleteProveedorByIdRequest, DeleteProveedorEndpoint, ISupplierService>(_proveedorService)
{
    [Tags("Inventario - Proveedores")]
    [HttpDelete(ProveedorEndpoints.Get, Name = "DeleteProveedor")]
    public override async Task<ActionResult> HandleAsync(
        [FromRoute] DeleteProveedorByIdRequest request,
        CancellationToken cancellationToken = new())
    {
        return await base.HandleAsync(request, cancellationToken);
    }

    protected override async Task<ActionResult> DeleteEntity(DeleteProveedorByIdRequest request, CancellationToken cancellationToken)
    {
        var eliminado = await _proveedorService.DeleteProveedorById(request, cancellationToken);
        if (!eliminado)
            return NotFound(new { message = $"No se encontró el proveedor con id {request.Id}." });

        TraceDeleted("Proveedor eliminado correctamente", request.Id);
        return Ok();
    }
}
