using ERP.TRAN.CrossLayers.API.Inventario.Recepcion.Responses;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Compras.Recepciones;
using ERP.TRAN.CrossLayers.Core.Utilities.Base.Enums;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.InventarioService.RecepcionService;

public partial class RecepcionCompraManager
{
    /// <summary>
    /// Obtiene el detalle de una recepción por Id, incluyendo las unidades serializadas recibidas.
    /// </summary>
    public async Task<RecepcionDetailDto?> GetById(int id, CancellationToken cancellationToken = default)
    {
        var r = await _context.RecepcionesDeCompra
            .Include(x => x.Detalles)
                .ThenInclude(d => d.DetalleOrdenCompra)
                    .ThenInclude(d => d.ProductoVariante)
                        .ThenInclude(v => v.ProductoBase)
            .Include(x => x.Unidades)
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (r == null) return null;

        var bodega = await _context.Warehouse.AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == r.BodegaId, cancellationToken);

        var unidadesPorDetalle = r.Unidades
            .GroupBy(u => u.DetalleRecepcionCompraId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return new RecepcionDetailDto(
            r.Id,
            r.OrdenCompraId,
            r.BodegaId,
            bodega?.Name ?? $"Bodega #{r.BodegaId}",
            r.Status.ToString(),
            r.Status.GetDisplayName(),
            r.FechaRecepcion,
            r.GuiaRemisionProveedor,
            r.Observaciones,
            r.Detalles.Select(d =>
            {
                var variante = d.DetalleOrdenCompra?.ProductoVariante;
                var productoBase = variante?.ProductoBase;
                var unidades = unidadesPorDetalle.GetValueOrDefault(d.Id) ?? [];
                return new DetalleRecepcionDto(
                    d.Id,
                    d.ProductoVarianteId,
                    productoBase?.Name,
                    variante?.SKU,
                    d.CantidadEsperada,
                    d.CantidadRecibida,
                    d.ObservacionItem,
                    d.DetalleOrdenCompraId,
                    variante?.Atributos,
                    productoBase?.RequiereSerial ?? false,
                    productoBase?.EsPerecedero ?? false,
                    d.Lote,
                    d.FechaVencimiento,
                    d.UbicacionFisica,
                    unidades.Select(u => new UnidadRecepcionDto(
                        u.Id,
                        u.SerialNumber,
                        u.Lote,
                        u.FechaVencimiento,
                        u.UbicacionFisica,
                        u.Estado.ToString(),
                        u.Estado.GetDisplayName(),
                        u.MotivoRechazo,
                        u.UnidadProductoId
                    )).ToList()
                );
            }).ToList()
        );
    }
}
