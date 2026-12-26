using ERP.TRAN.CrossLayers.API.Inventario.UnidadProducto.Responses;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.DATA.Services.InventarioService.UnidadProductoService;

public partial class UnidadProductoManager
{
    /// <summary>
    /// Obtiene la proyección completa de una unidad física para el modal de consulta.
    /// </summary>
    public async Task<UnidadProductoDetalleCompletoDto?> GetDetalleCompletoAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        var result = await (
            from x in context.UnidadesProductos.AsNoTracking()
            where x.Id == id

            // Venta asociada: una sola subconsulta con todo lo necesario (sin Include).
            let venta = context.SaleLineItems
                .Where(l => l.UnidadProductoId == x.Id)
                .OrderByDescending(l => l.Id)
                .Select(l => new
                {
                    l.SaleId,
                    l.Sale.SaleNumber,
                    l.Sale.Status,
                    l.Sale.CreatedAt
                })
                .FirstOrDefault()

            select new UnidadProductoDetalleCompletoDto(
                x.Id,
                x.SerialNumber ?? x.ProductoVariante.SKU,
                x.Status,
                x.Lote,
                x.FechaVencimiento,
                x.UbicacionFisica,
                x.CreatedAt,
                x.UpdatedAt,

                x.ProductoVarianteId,
                x.ProductoVariante.SKU,
                x.ProductoVariante.CodigoBarras,
                x.ProductoVariante.Atributos,
                x.ProductoVariante.Status,
                x.ProductoVariante.PrecioVenta,
                x.ProductoVariante.CostoUnitario,
                (x.ProductoVariante.PrecioVenta != null && x.ProductoVariante.PrecioVenta > 0)
                    ? x.ProductoVariante.PrecioVenta.Value
                    : x.ProductoVariante.ProductoBase.PrecioVenta,

                x.ProductoVariante.ProductoBase.Id,
                x.ProductoVariante.ProductoBase.Code,
                x.ProductoVariante.ProductoBase.Name,
                x.ProductoVariante.ProductoBase.Description,
                x.ProductoVariante.ProductoBase.ImagenUrl,
                x.ProductoVariante.ProductoBase.Marca != null
                    ? x.ProductoVariante.ProductoBase.Marca.Nombre
                    : null,
                x.ProductoVariante.ProductoBase.Categorias
                    .Select(c => c.Category.Name)
                    .ToList(),
                x.ProductoVariante.ProductoBase.Proveedores
                    .Select(p => p.Proveedor.Name)
                    .ToList(),
                x.ProductoVariante.ProductoBase.BaseStatus,
                x.ProductoVariante.ProductoBase.PrecioVenta,
                x.ProductoVariante.ProductoBase.CostoUnitario,
                x.ProductoVariante.ProductoBase.PorcentajeIVA,
                x.ProductoVariante.ProductoBase.PorcentajeICA,
                x.ProductoVariante.ProductoBase.ImpuestoEspecifico,
                x.ProductoVariante.ProductoBase.ArancelImportacion,
                x.ProductoVariante.ProductoBase.ExentoIVA,
                x.ProductoVariante.ProductoBase.GravadoICA,
                x.ProductoVariante.ProductoBase.CodigoTributario,
                x.ProductoVariante.ProductoBase.UnidadMedida,
                x.ProductoVariante.ProductoBase.RequiereSerial,
                x.ProductoVariante.ProductoBase.EsPerecedero,
                x.ProductoVariante.ProductoBase.Tags,
                x.ProductoVariante.ProductoBase.Notas,

                x.BodegaId,
                x.Bodega.Name ?? x.Bodega.Ubication ?? "Sin bodega",
                x.Bodega.Code,
                x.Bodega.Ubication,
                x.Bodega.Store != null ? x.Bodega.Store.Name : null,
                x.ProductoVariante.Stocks
                    .Where(s => s.WarehouseId == x.BodegaId)
                    .Select(s => (int?)s.CurrentStock)
                    .FirstOrDefault(),
                x.ProductoVariante.Stocks
                    .Where(s => s.WarehouseId == x.BodegaId)
                    .Select(s => (int?)s.StockReservado)
                    .FirstOrDefault(),
                x.ProductoVariante.Stocks
                    .Where(s => s.WarehouseId == x.BodegaId)
                    .Select(s => (int?)s.StockMinimo)
                    .FirstOrDefault(),

                venta != null ? (int?)venta.SaleId : null,
                venta != null ? venta.SaleNumber : null,
                venta != null ? (SaleStatus?)venta.Status : null,
                venta != null ? (DateTime?)venta.CreatedAt : null
            )
        ).FirstOrDefaultAsync(cancellationToken);

        if (result is null)
            logger.LogInformation("Unidad de producto no encontrada. Id: {Id}", id);

        return result;
    }
}