using ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.InventarioService.BaseProducto;

public partial class ProductoBaseManager
{
    /// <summary>
    /// Obtiene el detalle completo de un producto base, incluidas sus variantes,
    /// para la vista de consulta y el formulario de edición.
    /// </summary>
    public async Task<ProductoEditDto?> GetProductoForEditAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        var producto = await context.ProductoBase
            .AsNoTracking()
            .Include(p => p.Marca)
            .Include(p => p.Categorias)
                .ThenInclude(pc => pc.Category)
            .Include(p => p.Variantes)
                .ThenInclude(v => v.Stocks)
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

        if (producto == null)
            return null;

        return new ProductoEditDto(
            producto.Id,
            producto.Code,
            producto.Name,
            producto.Description,
            producto.PrecioVenta,
            producto.CostoUnitario,
            producto.PorcentajeIVA,
            producto.PorcentajeICA,
            producto.ImpuestoEspecifico,
            producto.ArancelImportacion,
            producto.ExentoIVA,
            producto.GravadoICA,
            producto.CodigoTributario,
            producto.Categorias
                .Select(pc => new CategoryDto(pc.CategoryId, pc.Category?.Name ?? string.Empty))
                .ToList(),
            producto.SupplierId,
            producto.MarcaId > 0 ? producto.MarcaId : null,
            producto.Marca?.Nombre,
            producto.UnidadMedida,
            producto.Peso,
            producto.Volumen,
            producto.Dimensiones,
            producto.ImagenUrl,
            producto.Notas,
            producto.Tags,
            producto.RequiereSerial,
            producto.EsPerecedero,
            producto.BaseStatus,
            producto.Variantes
                .OrderBy(v => v.SKU)
                .Select(v => new ProductoVarianteEditDto(
                    v.Id,
                    v.SKU,
                    v.CodigoBarras,
                    v.Atributos,
                    v.PrecioVenta,
                    v.CostoUnitario,
                    v.Stocks.Sum(s => s.CurrentStock),
                    v.Stocks.Sum(s => s.StockMinimo),
                    v.Status == ProductoVarianteStatus.Active,
                    v.CodigoProveedor
                ))
                .ToList()
        );
    }
}
