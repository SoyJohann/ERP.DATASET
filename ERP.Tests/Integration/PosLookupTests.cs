using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ERP.Tests.Integration;

/// <summary>
/// Pruebas de las búsquedas que alimentan el campo unificado del POS:
/// serial exacto, SKU/código de barras y texto parcial (nombre, marca, atributos).
/// </summary>
public class PosLookupTests : IntegrationTestBase
{
    [Fact]
    public async Task LookupPorSerial_DevuelveUnidadExactaConSerialYRequiereSerial()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var serial = Ids.SerialNumbers[0];

        var resultado = await sesion.Ventas.LookupProductByBarcodeAsync(serial, Ids.WarehouseId);

        Assert.True(resultado.IsSuccess, resultado.Error?.Message);
        var item = resultado.Value;
        Assert.NotNull(item);
        Assert.Equal(Ids.SerialVariantId, item!.ProductoVarianteId);
        Assert.Equal(serial, item.Serial);
        Assert.True(item.RequiereSerial);
        Assert.Equal(5, item.AvailableStock);
        Assert.Equal(50_000m, item.PrecioVenta);
    }

    [Fact]
    public async Task LookupPorSku_DevuelveVarianteNoSerializada()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var variante = await sesion.Db.ProductoVariantes
            .AsNoTracking()
            .SingleAsync(v => v.Id == Ids.SimpleVariantId);

        var resultado = await sesion.Ventas.LookupProductByBarcodeAsync(variante.SKU, Ids.WarehouseId);

        Assert.True(resultado.IsSuccess, resultado.Error?.Message);
        var item = resultado.Value;
        Assert.NotNull(item);
        Assert.Equal(Ids.SimpleVariantId, item!.ProductoVarianteId);
        Assert.Null(item.Serial);
        Assert.False(item.RequiereSerial);
        Assert.Equal(100, item.AvailableStock);
    }

    [Fact]
    public async Task BusquedaTexto_EncuentraPorNombreMarcaYAtributos()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);

        var variante = await sesion.Db.ProductoVariantes.SingleAsync(v => v.Id == Ids.SimpleVariantId);
        variante.Atributos = "{\"Color\":\"Rojo\",\"Capacidad\":\"128GB\"}";
        await sesion.Db.SaveChangesAsync();
        sesion.Db.ChangeTracker.Clear();

        var marca = await sesion.Db.Marca.AsNoTracking().SingleAsync(m => m.Id == Ids.MarcaId);

        var porMarca = await sesion.Ventas.SearchProductsForPosAsync(marca.Nombre, null, Ids.WarehouseId);
        Assert.True(porMarca.IsSuccess, porMarca.Error?.Message);
        Assert.Contains(porMarca.Value!, p => p.ProductoVarianteId == Ids.SimpleVariantId);
        Assert.Contains(porMarca.Value!, p => p.ProductoVarianteId == Ids.SerialVariantId);

        var porAtributo = await sesion.Ventas.SearchProductsForPosAsync("128gb", null, Ids.WarehouseId);
        Assert.True(porAtributo.IsSuccess, porAtributo.Error?.Message);
        var simple = Assert.Single(porAtributo.Value!);
        Assert.Equal(Ids.SimpleVariantId, simple.ProductoVarianteId);
        Assert.Equal("{\"Color\":\"Rojo\",\"Capacidad\":\"128GB\"}", simple.Atributos);
        Assert.False(simple.RequiereSerial);
        Assert.Equal(100, simple.AvailableStock);
    }
}
