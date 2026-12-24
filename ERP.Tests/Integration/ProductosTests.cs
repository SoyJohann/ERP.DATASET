using ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Request;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ERP.Tests.Integration;

public class ProductosTests : IntegrationTestBase
{
    [Fact]
    public async Task EditarProducto_ActualizaPrecioBaseYVariantes_YPosUsaNuevoPrecio()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);

        var producto = await sesion.Productos.GetProductoForEditAsync(Ids.SimpleProductBaseId);
        Assert.NotNull(producto);

        var request = new UpdateProductoRequest
        {
            Id = producto!.Id,
            Codigo = producto.Codigo,
            Nombre = producto.Nombre,
            Descripcion = producto.Descripcion,
            Costo_Unitario = producto.CostoUnitario,
            Precio_Venta = 25_000m,
            PorcentajeIVA = producto.PorcentajeIVA,
            PorcentajeICA = producto.PorcentajeICA,
            ImpuestoEspecifico = producto.ImpuestoEspecifico,
            ArancelImportacion = producto.ArancelImportacion,
            ExentoIVA = producto.ExentoIVA,
            GravadoICA = producto.GravadoICA,
            CodigoTributario = producto.CodigoTributario,
            CategoriasIds = producto.Categorias.Select(c => c.Id).ToList(),
            ProveedorId = producto.ProveedorId,
            MarcaId = producto.MarcaId,
            Unidad_Medida = producto.UnidadMedida,
            Peso = producto.Peso,
            Volumen = producto.Volumen,
            Dimensiones = producto.Dimensiones,
            Imagen_Url = producto.ImagenUrl,
            Notas = producto.Notas,
            Tags = producto.Tags,
            RequiereSerial = producto.RequiereSerial,
            EsPerecedero = producto.EsPerecedero,
            Estado = producto.Estado,
            AplicarPrecioBaseAVariantes = true,
            Variantes = producto.Variantes.Select(v => new UpdateProductoVarianteRequest
            {
                Id = v.Id,
                CodigoVariante = v.SKU,
                CodigoBarras = v.CodigoBarras,
                Atributos = v.Atributos,
                PrecioVenta = v.PrecioVenta,
                CostoUnitario = v.CostoUnitario,
                Activo = true
            }).ToList()
        };

        var actualizado = await sesion.Productos.UpdateProductoAsync(request);
        Assert.True(actualizado);

        sesion.Db.ChangeTracker.Clear();

        var baseDb = await sesion.Db.ProductoBase.AsNoTracking().SingleAsync(p => p.Id == Ids.SimpleProductBaseId);
        Assert.Equal(25_000m, baseDb.PrecioVenta);

        var varianteDb = await sesion.Db.ProductoVariantes.AsNoTracking().SingleAsync(v => v.Id == Ids.SimpleVariantId);
        Assert.Equal(25_000m, varianteDb.PrecioVenta);

        var lookup = await sesion.Ventas.LookupProductByBarcodeAsync(varianteDb.SKU.ToLower(), Ids.WarehouseId);
        Assert.True(lookup.IsSuccess, lookup.Error?.Message);
        Assert.Equal(25_000m, lookup.Value!.PrecioVenta);

        // Ahora actualizamos solo una variante con precio propio, sin propagar la base.
        request.Precio_Venta = 30_000m;
        request.AplicarPrecioBaseAVariantes = false;
        request.Variantes[0].PrecioVenta = 27_000m;

        Assert.True(await sesion.Productos.UpdateProductoAsync(request));

        sesion.Db.ChangeTracker.Clear();

        baseDb = await sesion.Db.ProductoBase.AsNoTracking().SingleAsync(p => p.Id == Ids.SimpleProductBaseId);
        varianteDb = await sesion.Db.ProductoVariantes.AsNoTracking().SingleAsync(v => v.Id == Ids.SimpleVariantId);

        Assert.Equal(30_000m, baseDb.PrecioVenta);
        Assert.Equal(27_000m, varianteDb.PrecioVenta);
    }

    [Fact]
    public async Task ListAsync_BuscaPorSkuSerialYNombre_SinDistinguirMayusculas()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);

        var variante = await sesion.Db.ProductoVariantes.AsNoTracking()
            .SingleAsync(v => v.Id == Ids.SimpleVariantId);

        var request = new ListProductRequest(1, 20);

        var porSku = (await sesion.Productos.ListAsync(
            request, variante.SKU.ToLower(), null, null, CancellationToken.None)).ToList();
        Assert.Contains(porSku, p => p.Id == Ids.SimpleProductBaseId);

        var porSerial = (await sesion.Productos.ListAsync(
            request, Ids.SerialNumbers[0].ToLower(), null, null, CancellationToken.None)).ToList();
        Assert.Contains(porSerial, p => p.Id == Ids.SerialProductBaseId);

        var porNombre = (await sesion.Productos.ListAsync(
            request, "PRODUCTO SIN SERIAL", null, null, CancellationToken.None)).ToList();
        Assert.Contains(porNombre, p => p.Id == Ids.SimpleProductBaseId);
    }

    [Fact]
    public async Task CrearProductoYVariante_QuedanActivosYDisponiblesEnPos()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);

        var codigo = $"NUEVO-{Guid.NewGuid().ToString("N")[..8]}".ToUpper();

        var productoId = await sesion.Productos.AddProductoAsync(new CreateProductoRequest
        {
            Codigo = codigo,
            Nombre = "Producto nuevo de prueba",
            Costo_Unitario = 9_000m,
            Precio_Venta = 15_000m,
            PorcentajeIVA = 0m,
            ExentoIVA = true,
            CategoriasIds = new List<int>(),
            MarcaId = Ids.MarcaId,
            Estado = ProductoBaseStatus.Active,
            RequiereSerial = false
        });

        Assert.True(productoId > 0);

        var varianteIds = await sesion.Variantes.AddProductoVariantes(new List<CreateProductoVarianteRequest>
        {
            new()
            {
                ProductoId = productoId,
                CodigoVariante = $"{codigo}-V1",
                CodigoBarras = $"BC-{codigo}",
                PrecioVenta = 15_000m,
                CostoUnitario = 9_000m
            }
        });

        Assert.Single(varianteIds);

        sesion.Db.ChangeTracker.Clear();

        var baseDb = await sesion.Db.ProductoBase.AsNoTracking().SingleAsync(p => p.Id == productoId);
        var varianteDb = await sesion.Db.ProductoVariantes.AsNoTracking().SingleAsync(v => v.Id == varianteIds[0]);

        Assert.Equal(ProductoBaseStatus.Active, baseDb.BaseStatus);
        Assert.Equal(ProductoVarianteStatus.Active, varianteDb.Status);

        var busqueda = await sesion.Ventas.SearchProductsForPosAsync($"{codigo}-V1".ToLower(), null, Ids.WarehouseId);
        Assert.True(busqueda.IsSuccess, busqueda.Error?.Message);
        Assert.Contains(busqueda.Value!, p => p.ProductoVarianteId == varianteIds[0]);
    }
}
