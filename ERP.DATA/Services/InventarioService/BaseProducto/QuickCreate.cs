using ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Responses;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.InventarioService.BaseProducto;

public partial class ProductoBaseManager
{
    /// <summary>
    /// Agrega una variante a un producto base existente desde la orden de compra.
    /// </summary>
    public async Task<ProductoVarianteDetailDto> CrearVarianteRapidaAsync(
        CrearVarianteRapidaRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.ProductoBaseId <= 0)
            throw new InvalidOperationException("Selecciona el producto base al que pertenece la nueva variante.");

        if (string.IsNullOrWhiteSpace(request.Sku))
            throw new InvalidOperationException("El SKU de la variante es obligatorio.");

        if (request.PrecioVenta is < 0 || request.CostoUnitario is < 0)
            throw new InvalidOperationException("El precio y el costo no pueden ser negativos.");

        var productoBase = await context.ProductoBase
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.ProductoBaseId, cancellationToken);

        if (productoBase == null)
            throw new InvalidOperationException($"El producto base #{request.ProductoBaseId} no existe.");

        var sku = request.Sku.Trim().ToUpper();
        await ValidarSkuDisponibleAsync(sku, cancellationToken);

        var variante = new ProductoVariante
        {
            ProductoBaseId = productoBase.Id,
            SKU = sku,
            CodigoBarras = Limpiar(request.CodigoBarras),
            CodigoProveedor = Limpiar(request.CodigoProveedor),
            Atributos = Limpiar(request.Atributos),
            PrecioVenta = request.PrecioVenta,
            CostoUnitario = request.CostoUnitario,
            Status = request.Activo ? ProductoVarianteStatus.Active : ProductoVarianteStatus.Inactivo,
            IsActive = request.Activo,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = 1
        };

        context.ProductoVariantes.Add(variante);
        await context.SaveChangesAsync(cancellationToken);

        return new ProductoVarianteDetailDto(
            variante.Id,
            variante.SKU,
            variante.Atributos,
            variante.PrecioVenta,
            variante.CostoUnitario,
            0,
            0,
            variante.CodigoBarras,
            variante.IsActive,
            variante.CodigoProveedor);
    }

    /// <summary>
    /// Crea un producto base con su primera variante usando solo los datos mínimos.
    /// No exige categoría; el resto de campos se completan después en la edición.
    /// </summary>
    public async Task<ProductoVarianteDetailDto> CrearProductoRapidoAsync(
        CrearProductoRapidoRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Codigo) || request.Codigo.Trim().Length < 3)
            throw new InvalidOperationException("El código base debe tener al menos 3 caracteres.");

        if (string.IsNullOrWhiteSpace(request.Nombre))
            throw new InvalidOperationException("El nombre del producto es obligatorio.");

        if (string.IsNullOrWhiteSpace(request.Sku))
            throw new InvalidOperationException("El SKU de la primera variante es obligatorio.");

        if (request.PrecioVenta < 0 || request.CostoUnitario < 0)
            throw new InvalidOperationException("El precio y el costo no pueden ser negativos.");

        var codigo = request.Codigo.Trim().ToUpper();
        var existeCodigo = await context.ProductoBase
            .AnyAsync(p => p.Code == codigo, cancellationToken);

        if (existeCodigo)
            throw new InvalidOperationException($"Ya existe un producto con el código '{codigo}'.");

        var sku = request.Sku.Trim().ToUpper();
        await ValidarSkuDisponibleAsync(sku, cancellationToken);

        if (request.ProveedorId is int proveedorId)
        {
            var proveedorExiste = await context.Supplier
                .AnyAsync(p => p.Id == proveedorId, cancellationToken);

            if (!proveedorExiste)
                throw new InvalidOperationException($"El proveedor #{proveedorId} no existe.");
        }

        var ahora = DateTime.UtcNow;
        Marca? marca = null;
        if (request.MarcaId is int marcaId && marcaId > 0)
        {
            marca = await context.Marca
                .FirstOrDefaultAsync(m => m.Id == marcaId, cancellationToken);
            if (marca == null)
                throw new InvalidOperationException($"La marca #{marcaId} no existe.");
        }
        else
        {
            marca = await context.Marca
                .FirstOrDefaultAsync(m => m.Nombre == "Sin Marca", cancellationToken);
            if (marca == null)
            {
                marca = new Marca
                {
                    Nombre = "Sin Marca",
                    Activa = true,
                    CreatedAt = ahora,
                    CreatedBy = 1,
                    IsActive = true
                };
            }
        }

        var variante = new ProductoVariante
        {
            SKU = sku,
            CodigoBarras = Limpiar(request.CodigoBarras),
            CodigoProveedor = Limpiar(request.CodigoProveedor),
            Atributos = Limpiar(request.Atributos),
            PrecioVenta = request.PrecioVenta,
            CostoUnitario = request.CostoUnitario,
            Status = ProductoVarianteStatus.Active,
            IsActive = true,
            CreatedAt = ahora,
            CreatedBy = 1
        };

        var producto = new ProductoBase
        {
            Code = codigo,
            Name = request.Nombre.Trim(),
            MarcaId = marca.Id,
            Marca = marca,
            CostoUnitario = request.CostoUnitario,
            PrecioVenta = request.PrecioVenta,
            PorcentajeIVA = 0.19m,
            UnidadMedida = "UND",
            RequiereSerial = request.RequiereSerial,
            EsPerecedero = request.EsPerecedero,
            SupplierId = request.ProveedorId,
            BaseStatus = ProductoBaseStatus.Active,
            IsActive = true,
            CreatedAt = ahora,
            CreatedBy = 1,
            Variantes = [variante]
        };

        if (request.ProveedorId is int supplierId)
        {
            producto.Proveedores.Add(new ProductoProveedor
            {
                ProveedorId = supplierId,
                CostoUnitario = request.CostoUnitario,
                CodigoProveedor = Limpiar(request.CodigoProveedor),
                EsPrincipal = true,
                CreatedAt = ahora,
                CreatedBy = 1,
                IsActive = true
            });
        }

        context.ProductoBase.Add(producto);
        await context.SaveChangesAsync(cancellationToken);

        return new ProductoVarianteDetailDto(
            variante.Id,
            variante.SKU,
            variante.Atributos,
            variante.PrecioVenta,
            variante.CostoUnitario,
            0,
            0,
            variante.CodigoBarras,
            variante.IsActive,
            variante.CodigoProveedor);
    }

    private async Task ValidarSkuDisponibleAsync(string sku, CancellationToken cancellationToken)
    {
        var existeSku = await context.ProductoVariantes
            .AnyAsync(v => v.SKU == sku, cancellationToken);

        if (existeSku)
            throw new InvalidOperationException($"Ya existe una variante con el SKU '{sku}'.");
    }

    private static string? Limpiar(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
