using ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.InventarioService.BaseProducto;

public partial class ProductoBaseManager
{
    /// <summary>
    /// Actualiza los datos del producto base, sus categorías y sus variantes.
    /// Permite actualizar el precio de venta base y, opcionalmente, propagarlo
    /// a todas las variantes para que el POS refleje el nuevo valor.
    /// </summary>
    public async Task<bool> UpdateProductoAsync(
        UpdateProductoRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!request.ParametersAreValid(out var validationErrors))
            throw new ArgumentException(validationErrors);

        var producto = await context.ProductoBase
            .Include(p => p.Variantes)
            .FirstOrDefaultAsync(p => p.Id == request.Id, cancellationToken);

        if (producto == null)
            return false;

        var codigoProducto = request.Codigo.Trim().ToUpper();

        var codigoDuplicado = await context.ProductoBase
            .AnyAsync(p => p.Id != request.Id && p.Code == codigoProducto, cancellationToken);

        if (codigoDuplicado)
            throw new InvalidOperationException($"Ya existe otro producto con el código '{codigoProducto}'.");

        // Validar categorías seleccionadas antes de modificar el producto.
        var categoriasSolicitadas = (request.CategoriasIds ?? new List<int>())
            .Distinct()
            .ToList();

        if (categoriasSolicitadas.Count > 0)
        {
            var categoriasExistentes = await context.Category
                .Where(c => categoriasSolicitadas.Contains(c.Id))
                .Select(c => c.Id)
                .ToListAsync(cancellationToken);

            var categoriasInexistentes = categoriasSolicitadas
                .Except(categoriasExistentes)
                .ToList();

            if (categoriasInexistentes.Count > 0)
                throw new InvalidOperationException(
                    $"No existen las categorías con id: {string.Join(", ", categoriasInexistentes)}.");
        }

        // Validar y normalizar las variantes recibidas.
        var variantesRequest = request.Variantes ?? new List<UpdateProductoVarianteRequest>();
        var variantesPorId = producto.Variantes.ToDictionary(v => v.Id);

        var variantesSkuVistas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var varianteRequest in variantesRequest)
        {
            if (!variantesPorId.TryGetValue(varianteRequest.Id, out var variante))
                throw new InvalidOperationException(
                    $"La variante con id {varianteRequest.Id} no pertenece al producto.");

            var sku = varianteRequest.CodigoVariante.Trim().ToUpper();

            if (!variantesSkuVistas.Add(sku))
                throw new InvalidOperationException($"El SKU '{sku}' está repetido en las variantes.");

            var skuDuplicado = await context.ProductoVariantes
                .AnyAsync(v => v.Id != variante.Id && v.SKU == sku, cancellationToken);

            if (skuDuplicado)
                throw new InvalidOperationException($"Ya existe una variante con el SKU '{sku}'.");

            variante.SKU = sku;
            variante.CodigoBarras = string.IsNullOrWhiteSpace(varianteRequest.CodigoBarras)
                ? null
                : varianteRequest.CodigoBarras.Trim();
            variante.Atributos = string.IsNullOrWhiteSpace(varianteRequest.Atributos)
                ? null
                : varianteRequest.Atributos.Trim();
            variante.CodigoProveedor = string.IsNullOrWhiteSpace(varianteRequest.CodigoProveedor)
                ? null
                : varianteRequest.CodigoProveedor.Trim();
            variante.PrecioVenta = varianteRequest.PrecioVenta;
            variante.CostoUnitario = varianteRequest.CostoUnitario;
            variante.Status = varianteRequest.Activo
                ? ProductoVarianteStatus.Active
                : ProductoVarianteStatus.Inactivo;
            variante.UpdatedAt = DateTime.UtcNow;
            variante.UpdatedBy = 1;
        }

        if (request.AplicarPrecioBaseAVariantes)
        {
            foreach (var variante in producto.Variantes)
            {
                variante.PrecioVenta = request.Precio_Venta;
                variante.UpdatedAt = DateTime.UtcNow;
                variante.UpdatedBy = 1;
            }
        }

        // Actualizar campos del producto base.
        producto.Code = codigoProducto;
        producto.Name = request.Nombre.Trim();
        producto.Description = string.IsNullOrWhiteSpace(request.Descripcion)
            ? null
            : request.Descripcion.Trim();
        producto.SupplierId = request.ProveedorId;
        producto.MarcaId = request.MarcaId ?? 0;
        producto.UnidadMedida = string.IsNullOrWhiteSpace(request.Unidad_Medida)
            ? "UND"
            : request.Unidad_Medida.Trim();
        producto.Peso = request.Peso;
        producto.Volumen = request.Volumen;
        producto.Dimensiones = string.IsNullOrWhiteSpace(request.Dimensiones)
            ? null
            : request.Dimensiones.Trim();
        producto.ImagenUrl = string.IsNullOrWhiteSpace(request.Imagen_Url)
            ? null
            : request.Imagen_Url.Trim();
        producto.Notas = string.IsNullOrWhiteSpace(request.Notas)
            ? null
            : request.Notas.Trim();
        producto.Tags = string.IsNullOrWhiteSpace(request.Tags)
            ? null
            : request.Tags.Trim();
        producto.CostoUnitario = request.Costo_Unitario;
        producto.PrecioVenta = request.Precio_Venta;
        producto.PorcentajeIVA = request.PorcentajeIVA;
        producto.PorcentajeICA = request.PorcentajeICA;
        producto.ImpuestoEspecifico = request.ImpuestoEspecifico;
        producto.ArancelImportacion = request.ArancelImportacion;
        producto.ExentoIVA = request.ExentoIVA;
        producto.GravadoICA = request.GravadoICA;
        producto.CodigoTributario = string.IsNullOrWhiteSpace(request.CodigoTributario)
            ? null
            : request.CodigoTributario.Trim();
        producto.EsPerecedero = request.EsPerecedero;
        producto.RequiereSerial = request.RequiereSerial;
        producto.BaseStatus = request.Estado;
        producto.IsActive = request.Estado == ProductoBaseStatus.Active;
        producto.UpdatedAt = DateTime.UtcNow;
        producto.UpdatedBy = 1;

        // Reemplazar categorías por diferencia para no romper el seguimiento de EF.
        var categoriasActuales = await context.ProductoBaseCategories
            .Where(pc => pc.ProductoBaseId == producto.Id)
            .ToListAsync(cancellationToken);

        var categoriasAEliminar = categoriasActuales
            .Where(pc => !categoriasSolicitadas.Contains(pc.CategoryId))
            .ToList();

        if (categoriasAEliminar.Count > 0)
            context.ProductoBaseCategories.RemoveRange(categoriasAEliminar);

        var categoriasActualesIds = categoriasActuales.Select(pc => pc.CategoryId).ToHashSet();
        var categoriasAAgregar = categoriasSolicitadas
            .Where(catId => !categoriasActualesIds.Contains(catId))
            .Select(catId => new ProductoBaseCategory
            {
                ProductoBaseId = producto.Id,
                CategoryId = catId
            })
            .ToList();

        if (categoriasAAgregar.Count > 0)
            context.ProductoBaseCategories.AddRange(categoriasAAgregar);

        await context.SaveChangesAsync(cancellationToken);
        return true;
    }
}
