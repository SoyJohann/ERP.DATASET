using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Responses;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using ERP.TRAN.CrossLayers.Core.Utilities.Pagination;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.Inventario.ProveedorService;

public partial class SupplierService
{
    public async Task<PagedList<ProveedorSummaryDto>> ListAsync(
        ListProveedorRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!request.ParametersAreValid(out var validationError))
            throw new ArgumentException(validationError, nameof(request));

        var query = context.Supplier
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim().ToLower();
            query = query.Where(p =>
                p.Name.ToLower().Contains(term) ||
                (p.Nit != null && p.Nit.ToLower().Contains(term)) ||
                (p.Address != null && p.Address.ToLower().Contains(term)) ||
                (p.Phone != null && p.Phone.ToLower().Contains(term)) ||
                (p.Email != null && p.Email.ToLower().Contains(term)));
        }

        if (request.Activo.HasValue)
            query = query.Where(p => p.IsActive == request.Activo.Value);

        if (request.MinDate.HasValue)
            query = query.Where(p => p.CreatedAt >= request.MinDate.Value);

        if (request.MaxDate.HasValue)
            query = query.Where(p => p.CreatedAt <= request.MaxDate.Value);

        query = ApplyOrdering(query, request.OrderBy);

        var dtoQuery = query.Select(p => new ProveedorSummaryDto(
            p.Id,
            p.Name,
            p.Nit,
            p.Phone,
            p.Email,
            p.Address,
            p.IsActive,
            p.CreatedAt));

        return await PagedList<ProveedorSummaryDto>.ToPagedListAsync(
            dtoQuery,
            request.PageNumber,
            request.PageSize);
    }

    private static IQueryable<Proveedor> ApplyOrdering(IQueryable<Proveedor> query, string? orderBy)
    {
        var parts = (orderBy ?? nameof(ProveedorDetailDto.Nombre))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var campo = parts.FirstOrDefault()?.ToLowerInvariant();
        var descendente = parts.Length > 1 &&
            parts[1].Equals("desc", StringComparison.OrdinalIgnoreCase);

        return campo switch
        {
            "id" => descendente ? query.OrderByDescending(p => p.Id) : query.OrderBy(p => p.Id),
            "nombre" or "name" => descendente ? query.OrderByDescending(p => p.Name) : query.OrderBy(p => p.Name),
            "nit" => descendente ? query.OrderByDescending(p => p.Nit) : query.OrderBy(p => p.Nit),
            "activo" or "isactive" => descendente ? query.OrderByDescending(p => p.IsActive) : query.OrderBy(p => p.IsActive),
            "fechacreacion" or "createdat" => descendente ? query.OrderByDescending(p => p.CreatedAt) : query.OrderBy(p => p.CreatedAt),
            "fechaactualizacion" or "updatedat" => descendente ? query.OrderByDescending(p => p.UpdatedAt) : query.OrderBy(p => p.UpdatedAt),
            _ => query.OrderBy(p => p.Name)
        };
    }
}
