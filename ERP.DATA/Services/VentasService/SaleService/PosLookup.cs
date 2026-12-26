using ERP.DATA.Repositories;
using ERP.TRAN.CrossLayers.API.Base.ResultPattern;
using ERP.TRAN.CrossLayers.API.Inventario.Categoria.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.UnidadProducto.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Responses;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.VentasService.SaleService;

public partial class SaleService
{
    public async Task<Result<BarcodeLookupResultDto?>> LookupProductByBarcodeAsync(
        string code,
        int warehouseId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
            return Result<BarcodeLookupResultDto?>.Success(null);

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        var cleanCode = code.Trim();
        var cleanCodeLower = cleanCode.ToLower();

        try
        {
            // 1. Buscar coincidencia exacta por Serial/IMEI (UnidadProducto).
            var unidadFisica = await db.UnidadesProductos
                .AsNoTracking()
                .Include(u => u.ProductoVariante)
                .ThenInclude(v => v.ProductoBase)
                .ThenInclude(b => b.Categorias).ThenInclude(productoBaseCategory => productoBaseCategory.Category)
                .FirstOrDefaultAsync(u => u.BodegaId == warehouseId &&
                                          u.SerialNumber.ToLower() == cleanCodeLower, cancellationToken);

            if (unidadFisica != null)
            {
                var errorEstado = ValidarEstadoSerial(unidadFisica.SerialNumber, unidadFisica.Status);
                if (errorEstado is not null)
                    return Result<BarcodeLookupResultDto?>.Failure(errorEstado);

                var variante = unidadFisica.ProductoVariante;
                var productoBase = variante.ProductoBase;
                var (stockVariante, _) = await ObtenerStockYEstadosUnidadesAsync(
                    db, warehouseId, variante.Id, cancellationToken);

                var taxRate = productoBase.ExentoIVA ? 0m : productoBase.PorcentajeIVA;
                var price = variante.PrecioVenta > 0 ? variante.PrecioVenta : productoBase.PrecioVenta;

                return Result<BarcodeLookupResultDto?>.Success(new BarcodeLookupResultDto(
                    productoBase.Id,
                    variante.Id,
                    productoBase.Name,
                    productoBase.Code,
                    variante.SKU,
                    variante.CodigoBarras ?? cleanCode,
                    unidadFisica.SerialNumber,
                    price ?? 0,
                    taxRate,
                    productoBase.ExentoIVA,
                    stockVariante,
                    productoBase.ImagenUrl,
                    productoBase.UnidadMedida ?? "UND",
                    productoBase.Categorias?.Select(s => new CategoriaDetailDto(s.Category.Id, s.Category.Name,
                        s.Category.Description, s.Category.CreatedAt, s.Category.UpdatedAt)).ToList(),
                    productoBase.RequiereSerial,
                    variante.Atributos
                ));
            }

            // 2. Buscar por Código de Barras o SKU de la Variante (ProductoVariante).
            var varianteMatch = await db.ProductoVariantes
                .AsNoTracking()
                .Include(v => v.ProductoBase)
                .ThenInclude(b => b.Categorias).ThenInclude(productoBaseCategory => productoBaseCategory.Category)
                .FirstOrDefaultAsync(v => v.Status == ProductoVarianteStatus.Active &&
                                          ((v.CodigoBarras != null && v.CodigoBarras.ToLower() == cleanCodeLower) ||
                                           v.SKU.ToLower() == cleanCodeLower), cancellationToken);

            if (varianteMatch != null)
            {
                var productoBase = varianteMatch.ProductoBase;
                var (stockVariante, estadosUnidades) = await ObtenerStockYEstadosUnidadesAsync(
                    db, warehouseId, varianteMatch.Id, cancellationToken);

                // También al buscar por SKU se debe validar el bloqueo por auditoría:
                // el stock de bodega no refleja el estado InAuditLock de las unidades.
                if (estadosUnidades.Count > 0)
                {
                    if (estadosUnidades.All(s => s == UnidadProductoStatus.InAuditLock))
                    {
                        return Result<BarcodeLookupResultDto?>.Failure(
                            new Error("Product.Blocked", "El producto está bloqueado por una auditoría."));
                    }

                    if (estadosUnidades.All(s => s is UnidadProductoStatus.InAuditLock or UnidadProductoStatus.Blocked))
                    {
                        return Result<BarcodeLookupResultDto?>.Failure(
                            new Error("Product.Blocked", "El producto está bloqueado y no está disponible para venta."));
                    }
                }

                var taxRate = productoBase.ExentoIVA ? 0m : productoBase.PorcentajeIVA;
                var price = varianteMatch.PrecioVenta > 0 ? varianteMatch.PrecioVenta : productoBase.PrecioVenta;

                return Result<BarcodeLookupResultDto?>.Success(new BarcodeLookupResultDto(
                    productoBase.Id, // LineaProductoId
                    varianteMatch.Id, // ProductoId
                    productoBase.Name, // Name
                    productoBase.Code, // Code
                    varianteMatch.SKU, // SKU
                    varianteMatch.CodigoBarras ?? cleanCode, // CodigoBarras
                    null, // Serial
                    price ?? 0, // PrecioVenta
                    taxRate, // PorcentajeIVA
                    productoBase.ExentoIVA, // ExentoIVA
                    stockVariante, // AvailableStock
                    productoBase.ImagenUrl, // ImagenUrl
                    productoBase.UnidadMedida ?? "UND", // UnidadMedida
                    productoBase.Categorias?.Select(s => new CategoriaDetailDto(s.Category.Id, s.Category.Name,
                        s.Category.Description, s.Category.CreatedAt, s.Category.UpdatedAt)).ToList(), // Categoria
                    productoBase.RequiereSerial,
                    varianteMatch.Atributos
                ));
            }

            return Result<BarcodeLookupResultDto?>.Success(null);
        }
        catch (Exception ex)
        {
            return Result<BarcodeLookupResultDto?>.Failure(new Error("Product.LookupFailed", ex.Message));
        }
    }

    private static async Task<(int Stock, List<UnidadProductoStatus> Estados)> ObtenerStockYEstadosUnidadesAsync(
        MainDataContext db,
        int warehouseId,
        int productoVarianteId,
        CancellationToken cancellationToken)
    {
        var stockBodega = await db.WarehouseStock
            .AsNoTracking()
            .Where(ws => ws.WarehouseId == warehouseId &&
                         ws.ProductoVarianteId == productoVarianteId)
            .Select(ws => ws.CurrentStock)
            .FirstOrDefaultAsync(cancellationToken);

        var estados = await db.UnidadesProductos
            .AsNoTracking()
            .Where(u => u.BodegaId == warehouseId &&
                        u.ProductoVarianteId == productoVarianteId)
            .Select(u => u.Status)
            .ToListAsync(cancellationToken);

        var stock = estados.Count == 0
            ? stockBodega
            : Math.Min(stockBodega, estados.Count(s => s == UnidadProductoStatus.Available));

        return (stock, estados);
    }

    public async Task<Result<List<BarcodeLookupResultDto>>> SearchProductsForPosAsync(
        string? query,
        List<int>? categoryIds,
        int warehouseId,
        int limit = 30,
        CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await Result<List<BarcodeLookupResultDto>>.TryAsync(async () =>
            {
                var variantesQuery = db.ProductoVariantes
                    .AsNoTracking()
                    .Include(v => v.ProductoBase)
                    .ThenInclude(b => b.Categorias)
                    .ThenInclude(ct => ct.Category)
                    .Where(v => v.Status == ProductoVarianteStatus.Active &&
                                v.ProductoBase.BaseStatus == ProductoBaseStatus.Active);
                if (categoryIds != null && categoryIds.Count > 0)
                {
                    variantesQuery = variantesQuery.Where(v =>
                        v.ProductoBase.Categorias.Any(ct => categoryIds.Contains(ct.CategoryId)));
                }

                if (!string.IsNullOrWhiteSpace(query))
                {
                    var cleanQuery = query.Trim().ToLower();
                    variantesQuery = variantesQuery.Where(v =>
                        v.ProductoBase.Name.ToLower().Contains(cleanQuery) ||
                        v.ProductoBase.Code.ToLower().Contains(cleanQuery) ||
                        (v.ProductoBase.Description != null && v.ProductoBase.Description.ToLower().Contains(cleanQuery)) ||
                        (v.ProductoBase.Marca != null && v.ProductoBase.Marca.Nombre.ToLower().Contains(cleanQuery)) ||
                        (v.SKU != null && v.SKU.ToLower().Contains(cleanQuery)) ||
                        (v.CodigoBarras != null && v.CodigoBarras.ToLower().Contains(cleanQuery)) ||
                        (v.CodigoProveedor != null && v.CodigoProveedor.ToLower().Contains(cleanQuery)) ||
                        (v.Atributos != null && v.Atributos.ToLower().Contains(cleanQuery)) ||
                        v.UnidadesFisicas.Any(u => u.SerialNumber.ToLower().Contains(cleanQuery)));
                }

                var variantes = await variantesQuery
                    .OrderBy(v => v.ProductoBase.Name)
                    .Take(limit)
                    .ToListAsync(cancellationToken);
                var varianteIds = variantes.Select(v => v.Id).ToList();
                // Cargar stock disponible de las variantes filtradas desde WarehouseStock
                var stockPorVariante = await db.WarehouseStock
                    .Where(ws => ws.WarehouseId == warehouseId && varianteIds.Contains(ws.ProductoVarianteId))
                    .ToDictionaryAsync(ws => ws.ProductoVarianteId, ws => ws.CurrentStock, cancellationToken);

                // Descontar del stock mostrado las unidades no disponibles (por ejemplo,
                // bloqueadas por auditoría) para que el POS no permita venderlas por SKU.
                var disponibilidadPorVariante = await db.UnidadesProductos
                    .AsNoTracking()
                    .Where(u => u.BodegaId == warehouseId && varianteIds.Contains(u.ProductoVarianteId))
                    .GroupBy(u => u.ProductoVarianteId)
                    .Select(g => new
                    {
                        ProductoVarianteId = g.Key,
                        Total = g.Count(),
                        Disponibles = g.Count(u => u.Status == UnidadProductoStatus.Available)
                    })
                    .ToListAsync(cancellationToken);
                var disponibilidadDict = disponibilidadPorVariante
                    .ToDictionary(x => x.ProductoVarianteId);

                var result = new List<BarcodeLookupResultDto>();
                foreach (var v in variantes)
                {
                    var b = v.ProductoBase;
                    var stockBase = stockPorVariante.TryGetValue(v.Id, out var qty) ? qty : 0;
                    var stock = disponibilidadDict.TryGetValue(v.Id, out var unidades) && unidades.Total > 0
                        ? Math.Min(stockBase, unidades.Disponibles)
                        : stockBase;
                    var taxRate = b.ExentoIVA ? 0m : b.PorcentajeIVA;
                    var price = v.PrecioVenta > 0 ? v.PrecioVenta : b.PrecioVenta;
                    result.Add(new BarcodeLookupResultDto(
                        b.Id,
                        v.Id,
                        b.Name,
                        b.Code,
                        v.SKU,
                        v.CodigoBarras ?? b.Code,
                        null,
                        price ?? 0,
                        taxRate,
                        b.ExentoIVA,
                        stock,
                        b.ImagenUrl,
                        b.UnidadMedida ?? "UND",
                        b.Categorias?.Select(s => new CategoriaDetailDto(s.Category.Id, s.Category.Name,
                            s.Category.Description, s.Category.CreatedAt, s.Category.UpdatedAt)).ToList(),
                        b.RequiereSerial,
                        v.Atributos
                    ));
                }

                return result;
            },
            ex => new Error("Pos.SearchProductsFailed", ex.Message));
    }
}