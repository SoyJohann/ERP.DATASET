using ERP.TRAN.CrossLayers.API.Inventario.Movimientos.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.Movimientos.Request;
using ERP.TRAN.CrossLayers.API.Inventario.UnidadProducto.Enums;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ERP.Tests.Integration;

public class InventarioTests : IntegrationTestBase
{
    [Fact]
    public async Task Entrada_IncrementaStock_CreaUnidadesYMovimientoKardex()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);

        var movimientoId = await sesion.Movimientos.Registrar(new RegistrarMovimientoEntradaRequest
        {
            ProductoVarianteId = Ids.SimpleVariantId,
            BodegaId = Ids.WarehouseId,
            Cantidad = 7,
            CostoUnitario = 12_000m,
            Motivo = "Entrada de prueba",
            ReferenciaTipo = "ajuste_manual"
        }, CancellationToken.None);

        var stock = await sesion.Db.WarehouseStock
            .AsNoTracking()
            .SingleAsync(s => s.WarehouseId == Ids.WarehouseId && s.ProductoVarianteId == Ids.SimpleVariantId);

        Assert.Equal(107, stock.CurrentStock); // 100 base + 7

        var movimiento = await sesion.Db.Movements.AsNoTracking().SingleAsync(m => m.Id == movimientoId);
        Assert.Equal(TipoMovimiento.Entrada, movimiento.Type);
        Assert.Equal(7, movimiento.Quantity);
        Assert.Equal(7, movimiento.RemainingQuantity);
        Assert.Equal(12_000m, movimiento.UnitCost);

        var unidadesCreadas = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .CountAsync(u => u.ProductoVarianteId == Ids.SimpleVariantId && u.BodegaId == Ids.WarehouseId);

        Assert.Equal(7, unidadesCreadas);

        var detalleKardex = await sesion.Db.UnitProductMovements
            .AsNoTracking()
            .CountAsync(upm => upm.MovimientoId == movimientoId);

        Assert.Equal(7, detalleKardex);
    }

    [Fact]
    public async Task Entrada_ConSeriales_ConservaLosSerialesDelProveedor()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);

        var seriales = new List<string> { "PROV-A", "PROV-B", "PROV-C" };

        await sesion.Movimientos.Registrar(new RegistrarMovimientoEntradaRequest
        {
            ProductoVarianteId = Ids.SerialVariantId,
            BodegaId = Ids.WarehouseId,
            Cantidad = seriales.Count,
            CostoUnitario = 35_000m,
            Motivo = "Compra con seriales",
            Seriales = seriales
        }, CancellationToken.None);

        var encontrados = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .Where(u => seriales.Contains(u.SerialNumber) && u.ProductoVarianteId == Ids.SerialVariantId)
            .Select(u => u.SerialNumber)
            .ToListAsync();

        Assert.Equal(seriales.OrderBy(x => x), encontrados.OrderBy(x => x));
    }

    [Fact]
    public async Task Salida_DescuentaStock_MarcaUnidadesVendidasYRegistraMovimiento()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);

        var dto = await sesion.Movimientos.RegistrarSalidaAsync(new CreateExitMovementRequest
        {
            ProductoVarianteId = Ids.SerialVariantId,
            BodegaId = Ids.WarehouseId,
            Cantidad = 2,
            Motivo = "Salida por merma"
        }, CancellationToken.None);

        var stock = await sesion.Db.WarehouseStock
            .AsNoTracking()
            .SingleAsync(s => s.WarehouseId == Ids.WarehouseId && s.ProductoVarianteId == Ids.SerialVariantId);

        Assert.Equal(3, stock.CurrentStock); // 5 base - 2

        var unidadesVendidas = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .CountAsync(u => u.ProductoVarianteId == Ids.SerialVariantId &&
                             u.Status == UnidadProductoStatus.Sold);

        Assert.Equal(2, unidadesVendidas);
        Assert.Equal(2, dto.Items.Count);
        Assert.Equal(TipoMovimiento.Salida, dto.TipoMovimiento);
        Assert.Equal(2, dto.Cantidad);
    }

    [Fact]
    public async Task DetalleCompleto_ProyectaUnidadVarianteProductoBodegaYStock()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);

        var unidad = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .SingleAsync(u => u.SerialNumber == Ids.SerialNumbers[0]);

        var detalle = await sesion.Unidades.GetDetalleCompletoAsync(unidad.Id, CancellationToken.None);

        Assert.NotNull(detalle);
        Assert.Equal(unidad.Id, detalle!.Id);
        Assert.Equal(Ids.SerialNumbers[0], detalle.Serial);
        Assert.Equal(UnidadProductoStatus.Available, detalle.EstadoUnidad);
        Assert.Equal("Rack Test", detalle.UbicacionFisica);
        Assert.Equal(Ids.SerialVariantId, detalle.ProductoVarianteId);
        Assert.StartsWith("SERIAL-", detalle.SKU);
        Assert.Equal("Producto serializado (test)", detalle.NombreProducto);
        Assert.StartsWith("SERIAL-", detalle.CodigoProducto);
        Assert.True(detalle.RequiereSerial);
        Assert.Equal(50_000m, detalle.PrecioVentaBase);
        Assert.Equal(50_000m, detalle.PrecioVentaEfectivo);
        Assert.Null(detalle.PrecioVentaVariante);
        Assert.NotNull(detalle.MarcaNombre);
        Assert.Equal(Ids.WarehouseId, detalle.BodegaId);
        Assert.Equal(5, detalle.StockActualBodega);
        Assert.Equal(0, detalle.StockReservadoBodega);
        Assert.NotNull(detalle.TiendaNombre);
    }

    [Fact]
    public async Task Salida_SinStockSuficiente_FallaYNoAlteraInventario()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);

        var stockAntes = await sesion.Db.WarehouseStock
            .AsNoTracking()
            .Where(s => s.WarehouseId == Ids.WarehouseId && s.ProductoVarianteId == Ids.SerialVariantId)
            .Select(s => s.CurrentStock)
            .SingleAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sesion.Movimientos.RegistrarSalidaAsync(new CreateExitMovementRequest
            {
                ProductoVarianteId = Ids.SerialVariantId,
                BodegaId = Ids.WarehouseId,
                Cantidad = 99,
                Motivo = "Salida imposible"
            }, CancellationToken.None));

        Assert.Contains("Stock insuficiente", ex.Message);

        sesion.Db.ChangeTracker.Clear();

        var stockDespues = await sesion.Db.WarehouseStock
            .AsNoTracking()
            .Where(s => s.WarehouseId == Ids.WarehouseId && s.ProductoVarianteId == Ids.SerialVariantId)
            .Select(s => s.CurrentStock)
            .SingleAsync();

        Assert.Equal(stockAntes, stockDespues);
    }
}
