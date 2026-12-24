using ERP.TRAN.CrossLayers.API.Inventario.Producto;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Requests;
using Microsoft.AspNetCore.Mvc;
using ProductoBaseManager = ERP.DATA.Services.InventarioService.BaseProducto.ProductoBaseManager;

namespace ERP.API.Controllers.Api.v1.Inventario.ProductoController;

public sealed class UpdateProductoEndpoint : ControllerBase
{
    private readonly ProductoBaseManager _productoManager;
    private readonly ILogger<UpdateProductoEndpoint> _logger;

    public UpdateProductoEndpoint(
        ProductoBaseManager productoManager,
        ILogger<UpdateProductoEndpoint> logger)
    {
        _productoManager = productoManager;
        _logger = logger;
    }

    [Tags("Inventario - Productos")]
    [HttpPatch(ProductEndpoints.Get, Name = "UpdateProducto")]
    [ProducesResponseType(typeof(object), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status404NotFound)]
    public async Task<ActionResult> HandleAsync(
        [FromRoute] int id,
        [FromBody] UpdateProductoRequest request,
        CancellationToken cancellationToken = default)
    {
        request.Id = id;

        if (!request.ParametersAreValid(out var errors))
            return BadRequest(new { message = errors });

        try
        {
            var updated = await _productoManager.UpdateProductoAsync(request, cancellationToken);

            if (!updated)
                return NotFound(new { message = $"No se encontró el producto con id {id}." });

            _logger.LogInformation("Producto con ID {ProductId} actualizado exitosamente", id);

            return Ok(new
            {
                id,
                message = "Producto actualizado correctamente"
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al actualizar el producto con ID {ProductId}", id);
            return StatusCode(500, new { message = "No fue posible actualizar el producto." });
        }
    }
}
