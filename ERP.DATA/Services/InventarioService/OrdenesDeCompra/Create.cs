using ERP.TRAN.CrossLayers.API.Base.ResultPattern;
using ERP.TRAN.CrossLayers.API.Inventario.OrdenDeCompra.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.OrdenDeCompra.Responses;
using ERP.TRAN.CrossLayers.API.Pos.Compras.Responses;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Compras;
using ERP.TRAN.CrossLayers.Core.Utilities.Base.Enums;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.InventarioService.OrdenesDeCompra;

public partial class OrdenesDeCompraManager
{
    public async Task<Result<OrdenCompraDetailDto>> Create(CreateOrdenCompraRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            if (request.Detalles == null || !request.Detalles.Any())
                return Result<OrdenCompraDetailDto>.Failure(Error.Failure("OrdenCompra.EmptyDetails", "La orden de compra debe contener al menos un detalle."));

            var proveedor = await _context.Proveedores
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == request.ProveedorId, cancellationToken);

            if (proveedor == null)
                return Result<OrdenCompraDetailDto>.Failure(Error.Failure("OrdenCompra.ProveedorNotFound", "El proveedor especificado no existe."));

            var varianteIds = request.Detalles.Select(d => d.ProductoVarianteId).Distinct().ToList();
            var variantes = await _context.ProductoVariantes
                .Include(v => v.ProductoBase)
                .AsNoTracking()
                .Where(v => varianteIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, cancellationToken);

            var faltantes = varianteIds.Where(id => !variantes.ContainsKey(id)).ToList();
            if (faltantes.Count > 0)
                return Result<OrdenCompraDetailDto>.Failure(Error.Failure("OrdenCompra.VariantNotFound",
                    $"No existe la variante de producto #{faltantes[0]}."));

            foreach (var (detalle, index) in request.Detalles.Select((d, i) => (d, i)))
            {
                var variante = variantes[detalle.ProductoVarianteId];
                if (variante.ProductoBase.RequiereSerial && decimal.Truncate(detalle.Cantidad) != detalle.Cantidad)
                    return Result<OrdenCompraDetailDto>.Failure(Error.Validation("OrdenCompra.SerializedIntegerQuantity",
                        $"Detalle {index + 1}: la variante '{variante.SKU}' requiere serial y la cantidad debe ser un número entero."));
            }

            var user = await userManager.GetUserAuthenticate();

            var ordenCompra = new OrdenCompra
            {
                ProveedorId = request.ProveedorId,
                Fecha = DateTime.UtcNow,
                Status = OrdenCompraStatus.PendingApproval,
                CreatedBy = user.Value.Id,
                CreatedAt = DateTime.UtcNow,
                Detalles = request.Detalles.Select(d => new DetalleOrdenCompra
                {
                    ProductoVarianteId = d.ProductoVarianteId,
                    Cantidad = d.Cantidad,
                    CostoUnitario = d.CostoUnitario,
                    Descuento = d.Descuento,
                    Impuesto = d.Impuesto,
                    Total = (d.Cantidad * d.CostoUnitario) - d.Descuento + d.Impuesto
                }).ToList(),
                Observaciones = request.Observaciones?
                    .Where(obs => !string.IsNullOrWhiteSpace(obs))
                    .Select(obs => new OrdenCompraObservaciones
                    {
                        Texto = obs,
                        Fecha = DateTime.UtcNow,
                        EstadoAsociado = OrdenCompraStatus.PendingApproval
                    }).ToList() ?? new List<OrdenCompraObservaciones>()
            };

            ordenCompra.Subtotal = ordenCompra.Detalles.Sum(d => (d.Cantidad * d.CostoUnitario) - d.Descuento);
            ordenCompra.Impuestos = ordenCompra.Detalles.Sum(d => d.Impuesto);
            ordenCompra.Total = ordenCompra.Subtotal + ordenCompra.Impuestos;

            _context.OrdenesDeCompra.Add(ordenCompra);
            await _context.SaveChangesAsync(cancellationToken);

            var dto = new OrdenCompraDetailDto(
                ordenCompra.Id,
                proveedor.Id,
                proveedor.Name,
                ordenCompra.Status.ToString(),
                ordenCompra.Status.GetDisplayName(),
                ordenCompra.Fecha,
                ordenCompra.Subtotal,
                ordenCompra.Impuestos,
                ordenCompra.Total,
                null,
                null,
                ordenCompra.Detalles.Select(d =>
                {
                    var v = variantes[d.ProductoVarianteId];
                    return new DetalleOrdenCompraDto(
                        d.Id,
                        d.ProductoVarianteId,
                        v.ProductoBase.Name,
                        v.SKU,
                        d.Cantidad,
                        d.CostoUnitario,
                        d.Descuento,
                        d.Impuesto,
                        d.Total,
                        v.Atributos,
                        v.PrecioVenta ?? v.ProductoBase.PrecioVenta,
                        v.ProductoBase.RequiereSerial,
                        v.ProductoBase.EsPerecedero,
                        v.ProductoBase.Id
                    );
                }).ToList(),
                ordenCompra.Observaciones.Select(c => new OrdenCompraComentarioDto(
                    c.Id,
                    c.Texto,
                    c.Fecha,
                    c.EstadoAsociado.ToString()
                )).ToList()
            );

            return Result<OrdenCompraDetailDto>.Success(dto);
        }
        catch (Exception e)
        {
            return Result<OrdenCompraDetailDto>.Failure(
                Error.Failure("OrdenCompra.CreationError", e.Message)
            );
        }
    }
}
