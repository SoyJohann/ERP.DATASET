using ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Responses;
using ERP.TRAN.CrossLayers.Core.Utilities.Pagination;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.InventarioService.BaseProducto;

public partial class ProductoBaseManager
{
    public async Task<PagedList<ProductoSummaryDto>> ListAsync(
        ListProductRequest request,
        string? searchTerm,
        string? categoryName,
        string? stockFilter,
        CancellationToken cancellationToken)
    {
        var query = context.ProductoBase
            .AsNoTracking()
            .Include(p => p.Categorias)
            .Include(p => p.Marca)
            .Include(p => p.Proveedores)
                .ThenInclude(pp => pp.Proveedor)
            .Include(p => p.Variantes)
                .ThenInclude(v => v.Stocks)
            .AsQueryable();

        // 1. Filtro por búsqueda unificada (sin distinguir mayúsculas):
        // nombre, código base, descripción, categoría, marca, proveedor,
        // SKU/código de barras/atributos de variantes y seriales de unidades físicas.
        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var term = searchTerm.Trim().ToLower();

            query = query.Where(p =>
                p.Name.ToLower().Contains(term) ||
                p.Code.ToLower().Contains(term) ||
                (p.Description != null && p.Description.ToLower().Contains(term)) ||
                p.Categorias.Any(s => s.Category.Name.ToLower().Contains(term)) ||
                (p.Marca != null && p.Marca.Nombre.ToLower().Contains(term)) ||
                p.Proveedores.Any(pp => pp.Proveedor.Name.ToLower().Contains(term) ||
                    (pp.CodigoProveedor != null && pp.CodigoProveedor.ToLower().Contains(term))) ||
                p.Variantes.Any(v =>
                    v.SKU.ToLower().Contains(term) ||
                    (v.CodigoBarras != null && v.CodigoBarras.ToLower().Contains(term)) ||
                    (v.CodigoProveedor != null && v.CodigoProveedor.ToLower().Contains(term)) ||
                    (v.Atributos != null && v.Atributos.ToLower().Contains(term)) ||
                    v.UnidadesFisicas.Any(u => u.SerialNumber.ToLower().Contains(term))
                )
            );
        }
        
        // 2. Filtro por categoría
        if (!string.IsNullOrWhiteSpace(categoryName))
        {
            query = query.Where(p =>
                p.Categorias.Any(s => s.Category.Name == categoryName));
        }

        // 3. Filtro por estado de stock
        if (stockFilter == "low")
        {
            query = query.Where(p =>
                p.Variantes
                    .SelectMany(v => v.Stocks)
                    .Sum(s => s.CurrentStock)
                <
                p.Variantes
                    .SelectMany(v => v.Stocks)
                    .Sum(s => s.StockMinimo));
        }
        else if (stockFilter == "normal")
        {
            query = query.Where(p =>
                p.Variantes
                    .SelectMany(v => v.Stocks)
                    .Sum(s => s.CurrentStock)
                >=
                p.Variantes
                    .SelectMany(v => v.Stocks)
                    .Sum(s => s.StockMinimo));
        }

        // 4. Filtro por estado del producto
        if (!string.IsNullOrWhiteSpace(request.StatusFilter) &&
            int.TryParse(request.StatusFilter, out var statusValue) &&
            Enum.IsDefined(typeof(ProductoBaseStatus), statusValue))
        {
            var status = (ProductoBaseStatus)statusValue;
            query = query.Where(p => p.BaseStatus == status);
        }

        // 5. Proyección a DTO
        var dtoQuery = query.Select(p => new ProductoSummaryDto(
            p.Id,
            p.Code,
            p.Name,
            p.Description,
            p.PrecioVenta,
            p.CostoUnitario,
            p.UnidadMedida,
            p.EsPerecedero,
            // Categoría
            p.Categorias.Select(s=> new CategoryDto(s.Category.Id,s.Category.Name)).ToList(),
            // Marca
            p.Marca != null
                ? p.Marca.Nombre
                : "Sin Marca",
            p.Proveedores
                .Select(pp => pp.Proveedor.Name)
                .ToList(),
            p.ImagenUrl,
            p.Tags,
            p.BaseStatus == ProductoBaseStatus.Active,
            // Variantes
            p.Variantes != null
                ? p.Variantes.Select(v => new ProductoVarianteDetailDto(
                    v.Id,
                    v.SKU,
                    v.Atributos,
                    v.PrecioVenta,
                    v.CostoUnitario,

                    // Stock actual
                    v.Stocks != null
                        ? v.Stocks.Sum(s => s.CurrentStock)
                        : 0,

                    // Stock mínimo
                    v.Stocks != null
                        ? v.Stocks.Sum(s => s.StockMinimo)
                        : 0,

                    v.CodigoBarras,
                    v.IsActive,
                    v.CodigoProveedor
                )).ToList()
                : new List<ProductoVarianteDetailDto>(),
            p.BaseStatus,
            p.RequiereSerial
        ));

        // 5. Paginación
        return await PagedList<ProductoSummaryDto>.ToPagedListAsync(
            dtoQuery,
            request.PageNumber,
            request.PageSize
        );
    }
}

