using ERP.DATA.Repositories;
using ERP.DATA.Services.VentasService.SaleService;
using ERP.TRAN.CrossLayers.API.Inventario.Audit.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.Audit.Request;
using ERP.TRAN.CrossLayers.API.Inventario.Auditorias.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.UnidadProducto.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Requests;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Requests;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ERP.Tests.Integration;

public class VentasTests : IntegrationTestBase
{
    [Fact]
    public async Task VentaEnEfectivo_DescuentaStock_ActualizaTurnoYPermiteCierreCuadrado()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        var venta = await sesion.Ventas.CreateAsync(VentaEfectivo(shiftId, Ids.SerialNumbers[0]));

        Assert.True(venta.IsSuccess, venta.Error.Message);
        Assert.Equal(50_000m, venta.Value.Total);

        sesion.Db.ChangeTracker.Clear();

        var stock = await StockAsync(sesion, Ids.SerialVariantId);
        Assert.Equal(4, stock); // 5 sembradas - 1 vendida

        var unidad = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .SingleAsync(u => u.SerialNumber == Ids.SerialNumbers[0]);
        Assert.Equal(UnidadProductoStatus.Sold, unidad.Status);

        var turno = await sesion.Db.PosShifts.AsNoTracking().SingleAsync(s => s.Id == shiftId);
        Assert.Equal(50_000m, turno.CashSales);
        Assert.Equal(150_000m, turno.TotalExpectedCash);
        Assert.Equal(0m, turno.CreditSales);

        var cierre = await sesion.Caja.CierreCaja(new CloseShiftRequest
        {
            PosShiftId = shiftId,
            ActualCash = 150_000m,
            Notes = "Cierre de prueba"
        }, Ids.Cashier1Id, CancellationToken.None);

        Assert.Equal(PosShiftStatus.Closed, cierre.Status);
        Assert.Equal(150_000m, cierre.TotalExpectedCash);
        Assert.Equal(0m, cierre.Difference);
    }

    [Fact]
    public async Task VentaACredito_AcumulaCreditoYNoAfectaEfectivoEsperado()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        var request = VentaEfectivo(shiftId, Ids.SerialNumbers[0]);
        request.PaymentMethod = PaymentMethod.Credit;
        request.PaymentAmount = 0m;
        request.CashReceived = null;

        var venta = await sesion.Ventas.CreateAsync(request);
        Assert.True(venta.IsSuccess, venta.Error.Message);

        sesion.Db.ChangeTracker.Clear();

        var turno = await sesion.Db.PosShifts.AsNoTracking().SingleAsync(s => s.Id == shiftId);
        Assert.Equal(0m, turno.CashSales);
        Assert.Equal(50_000m, turno.CreditSales);
        Assert.Equal(100_000m, turno.TotalExpectedCash); // el crédito no entra al cajón
    }

    [Fact]
    public async Task AnulacionVenta_RestauraInventarioYRevierteTotalesDelTurno()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        var venta = await sesion.Ventas.CreateAsync(VentaEfectivo(shiftId, Ids.SerialNumbers[0]));
        Assert.True(venta.IsSuccess, venta.Error.Message);

        var anulacion = await sesion.Ventas.CancelSaleAsync(
            venta.Value.Id,
            "Devolución del cliente",
            Ids.Cashier1Id,
            CancellationToken.None);

        Assert.True(anulacion.IsSuccess, anulacion.Error.Message);

        sesion.Db.ChangeTracker.Clear();

        Assert.Equal(5, await StockAsync(sesion, Ids.SerialVariantId));

        var unidad = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .SingleAsync(u => u.SerialNumber == Ids.SerialNumbers[0]);
        Assert.Equal(UnidadProductoStatus.Available, unidad.Status);

        var ventaBd = await sesion.Db.Sales.AsNoTracking().SingleAsync(s => s.Id == venta.Value.Id);
        Assert.Equal(SaleStatus.Cancelled, ventaBd.Status);

        var turno = await sesion.Db.PosShifts.AsNoTracking().SingleAsync(s => s.Id == shiftId);
        Assert.Equal(0m, turno.CashSales);
        Assert.Equal(100_000m, turno.TotalExpectedCash);
    }

    [Fact]
    public async Task HistorialVentas_FiltraPorRangoDeFechas()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        var venta = await sesion.Ventas.CreateAsync(VentaEfectivo(shiftId, Ids.SerialNumbers[0]));
        Assert.True(venta.IsSuccess, venta.Error.Message);

        var hoy = DateTime.UtcNow.Date;

        var dentroDelRango = await sesion.Ventas.ListPagedAsync(new ListSalesRequest
        {
            MinDate = hoy.AddDays(-1),
            MaxDate = hoy.AddDays(1),
            PageNumber = 1,
            PageSize = 20
        });

        Assert.Contains(dentroDelRango, v => v.Id == venta.Value.Id);

        var fueraDelRango = await sesion.Ventas.ListPagedAsync(new ListSalesRequest
        {
            MinDate = hoy.AddDays(2),
            PageNumber = 1,
            PageSize = 20
        });

        Assert.DoesNotContain(fueraDelRango, v => v.Id == venta.Value.Id);
    }

    [Fact]
    public async Task DetalleUnidad_ProyectaVentaAsociadaSinInclude()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        var unidad = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .SingleAsync(u => u.SerialNumber == Ids.SerialNumbers[0]);

        var detalleAntes = await sesion.Unidades.GetDetalleCompletoAsync(unidad.Id, CancellationToken.None);
        Assert.NotNull(detalleAntes);
        Assert.Equal(UnidadProductoStatus.Available, detalleAntes!.EstadoUnidad);
        Assert.Null(detalleAntes.VentaId);
        Assert.Null(detalleAntes.VentaNumero);
        Assert.Null(detalleAntes.VentaEstado);
        Assert.Null(detalleAntes.VentaFecha);

        var venta = await sesion.Ventas.CreateAsync(VentaEfectivo(shiftId, Ids.SerialNumbers[0]));
        Assert.True(venta.IsSuccess, venta.Error.Message);

        var detalleVendida = await sesion.Unidades.GetDetalleCompletoAsync(unidad.Id, CancellationToken.None);
        Assert.NotNull(detalleVendida);
        Assert.Equal(UnidadProductoStatus.Sold, detalleVendida!.EstadoUnidad);
        Assert.Equal(venta.Value.Id, detalleVendida.VentaId);
        Assert.Equal(venta.Value.SaleNumber, detalleVendida.VentaNumero);
        Assert.Equal(SaleStatus.Completed, detalleVendida.VentaEstado);
        Assert.NotNull(detalleVendida.VentaFecha);

        var anulacion = await sesion.Ventas.CancelSaleAsync(
            venta.Value.Id,
            "Devolución para verificar historial",
            Ids.Cashier1Id,
            CancellationToken.None);
        Assert.True(anulacion.IsSuccess, anulacion.Error.Message);

        var detalleAnulada = await sesion.Unidades.GetDetalleCompletoAsync(unidad.Id, CancellationToken.None);
        Assert.NotNull(detalleAnulada);
        Assert.Equal(UnidadProductoStatus.Available, detalleAnulada!.EstadoUnidad);
        Assert.Equal(venta.Value.Id, detalleAnulada.VentaId);
        Assert.Equal(venta.Value.SaleNumber, detalleAnulada.VentaNumero);
        Assert.Equal(SaleStatus.Cancelled, detalleAnulada.VentaEstado);
        Assert.NotNull(detalleAnulada.VentaFecha);
    }

    [Fact]
    public async Task Venta_SinTurnoAbierto_ConTerminal_EsRechazada()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);

        var request = VentaEfectivo(shiftId: 0, Ids.SerialNumbers[0]);

        var venta = await sesion.Ventas.CreateAsync(request);

        Assert.True(venta.IsFailure);
        Assert.Contains("turno", venta.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(5, await StockAsync(sesion, Ids.SerialVariantId));
    }

    [Fact]
    public async Task Venta_SobreTurnoDeOtroCajero_EsRechazada()
    {
        await using var sesionA = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesionA, 100_000m);

        await using var sesionB = ErpTestSession.Create(Ids.Cashier2Id);
        var request = VentaEfectivo(shiftId, Ids.SerialNumbers[0]);
        request._CreatorAuth0Id = Ids.Cashier2Id;

        var venta = await sesionB.Ventas.CreateAsync(request);

        Assert.True(venta.IsFailure);
        Assert.Contains("no pertenece", venta.Error.Message);
    }

    [Fact]
    public async Task DosVentasConsecutivas_EnElMismoContexto_NoFallanPorConcurrencia()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        var turno = await sesion.Caja.GetActiveShiftForUserAsync(Ids.Cashier1Id);
        Assert.NotNull(turno);
        var catalogo = await sesion.Ventas.SearchProductsForPosAsync(null, null, Ids.WarehouseId, 50);
        Assert.True(catalogo.IsSuccess, catalogo.Error?.Message);
        var lookup = await sesion.Ventas.LookupProductByBarcodeAsync(Ids.SerialNumbers[0], Ids.WarehouseId);
        Assert.True(lookup.IsSuccess, lookup.Error?.Message);
        var disponible = await sesion.Ventas.GetAvailableStockAsync(Ids.SerialVariantId, Ids.WarehouseId);
        Assert.Equal(5, disponible);

        var primera = await sesion.Ventas.CreateAsync(VentaEfectivo(shiftId, Ids.SerialNumbers[0]));
        Assert.True(primera.IsSuccess, primera.Error.Message);

        catalogo = await sesion.Ventas.SearchProductsForPosAsync(null, null, Ids.WarehouseId, 50);
        Assert.True(catalogo.IsSuccess, catalogo.Error?.Message);
        lookup = await sesion.Ventas.LookupProductByBarcodeAsync(Ids.SerialNumbers[1], Ids.WarehouseId);
        Assert.True(lookup.IsSuccess, lookup.Error?.Message);
        disponible = await sesion.Ventas.GetAvailableStockAsync(Ids.SerialVariantId, Ids.WarehouseId);
        Assert.Equal(4, disponible);

        var segunda = await sesion.Ventas.CreateAsync(VentaEfectivo(shiftId, Ids.SerialNumbers[1]));
        Assert.True(segunda.IsSuccess, segunda.Error.Message);

        Assert.Equal(3, await StockAsync(sesion, Ids.SerialVariantId));
    }

    [Fact]
    public async Task Venta_ConContextoCompartidoConEntidadObsoleta_UsaContextoAisladoYVende()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        // Simula el DbContext scoped del circuito con una unidad ya rastreada
        // cuyo RowVersion queda obsoleto tras otra operación.
        var unidadRastreada = await sesion.Db.UnidadesProductos
            .SingleAsync(u => u.SerialNumber == Ids.SerialNumbers[0]);

        await using (var otroContexto = PostgresTestDatabase.CreateContext())
        {
            await otroContexto.Database.ExecuteSqlInterpolatedAsync(
                $"""UPDATE "UnidadesProductos" SET "UbicacionFisica" = 'Rack Actualizado' WHERE "Id" = {unidadRastreada.Id}""");
        }

        var ventasConFactory = new SaleService(
            NullLogger<SaleService>.Instance,
            PostgresTestDatabase.CreateContextFactory());

        var venta = await ventasConFactory.CreateAsync(VentaEfectivo(shiftId, Ids.SerialNumbers[0]));

        Assert.True(venta.IsSuccess, venta.Error.Message);
        Assert.Equal(1, venta.Value.Lines.Count);
        Assert.Equal(Ids.SerialNumbers[0], venta.Value.Lines[0].SerialNumber);
    }

    [Fact]
    public async Task VentaSerializada_SinSerialYCantidadMayorAUno_AsignaUnidadesMasAntiguasFIFO()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        var venta = await sesion.Ventas.CreateAsync(
            VentaSerializada(shiftId, quantity: 3, serial: null));

        Assert.True(venta.IsSuccess, venta.Error.Message);
        Assert.Equal(150_000m, venta.Value.Total);
        Assert.Equal(3, venta.Value.Lines.Count);

        var serialesEsperados = Ids.SerialNumbers.Take(3).ToList();
        Assert.Equal(
            serialesEsperados.OrderBy(x => x),
            venta.Value.Lines.Select(l => l.SerialNumber!).OrderBy(x => x));
        Assert.All(venta.Value.Lines, l => Assert.Equal(1, l.Quantity));

        sesion.Db.ChangeTracker.Clear();

        Assert.Equal(2, await StockAsync(sesion, Ids.SerialVariantId));

        var unidades = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .Where(u => u.ProductoVarianteId == Ids.SerialVariantId)
            .OrderBy(u => u.CreatedAt)
            .ToListAsync();
        Assert.All(unidades.Take(3), u => Assert.Equal(UnidadProductoStatus.Sold, u.Status));
        Assert.All(unidades.Skip(3), u => Assert.Equal(UnidadProductoStatus.Available, u.Status));
    }

    [Fact]
    public async Task VentaSerializada_SerialElegidoYCantidadMayorAUno_CompletaConFIFO()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        var venta = await sesion.Ventas.CreateAsync(
            VentaSerializada(shiftId, quantity: 2, serial: Ids.SerialNumbers[1]));

        Assert.True(venta.IsSuccess, venta.Error.Message);
        Assert.Equal(100_000m, venta.Value.Total);

        var serialesEsperados = Ids.SerialNumbers.Take(2).OrderBy(x => x).ToList();
        Assert.Equal(
            serialesEsperados,
            venta.Value.Lines.Select(l => l.SerialNumber!).OrderBy(x => x));
    }

    [Fact]
    public async Task VentaSerializada_FifoEstricto_ConSerialElegidoYCantidadTres_DespachaLasMasAntiguas()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var parametros = await sesion.Db.Parametros.SingleAsync();
        parametros.ForzarFifoEstricto = true;
        await sesion.Db.SaveChangesAsync();
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        var venta = await sesion.Ventas.CreateAsync(
            VentaSerializada(shiftId, quantity: 3, serial: Ids.SerialNumbers[1]));

        Assert.True(venta.IsSuccess, venta.Error.Message);
        Assert.Equal(3, venta.Value.Lines.Count);

        var serialesEsperados = Ids.SerialNumbers.Take(3).OrderBy(x => x).ToList();
        Assert.Equal(
            serialesEsperados,
            venta.Value.Lines.Select(l => l.SerialNumber!).OrderBy(x => x));
    }

    [Fact]
    public async Task VentaSerializada_FifoEstricto_RechazaSerialFueraDeLasMasAntiguas()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var parametros = await sesion.Db.Parametros.SingleAsync();
        parametros.ForzarFifoEstricto = true;
        await sesion.Db.SaveChangesAsync();
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        var venta = await sesion.Ventas.CreateAsync(
            VentaSerializada(shiftId, quantity: 1, serial: Ids.SerialNumbers[3]));

        Assert.True(venta.IsFailure);
        Assert.Contains("FIFO estricto", venta.Error.Message);
        Assert.Equal(5, await StockAsync(sesion, Ids.SerialVariantId));
    }

    [Fact]
    public async Task VentaSerializada_SinUnidadesSuficientes_EsRechazada()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        var venta = await sesion.Ventas.CreateAsync(
            VentaSerializada(shiftId, quantity: 6, serial: null));

        Assert.True(venta.IsFailure);
        Assert.Contains("Disponible: 5", venta.Error.Message);
        Assert.Equal(5, await StockAsync(sesion, Ids.SerialVariantId));
    }

    [Fact]
    public async Task VentaPorSku_ConUnidadesNoSerializadasBloqueadasPorAuditoria_EsRechazadaYNoDescuentaStock()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        // La variante simple del seed no trae unidades físicas; se crean para poder
        // bloquearlas con una auditoría real (como ocurre con inventario recibido).
        sesion.Db.UnidadesProductos.AddRange(
            new UnidadProducto
            {
                ProductoVarianteId = Ids.SimpleVariantId,
                BodegaId = Ids.WarehouseId,
                SerialNumber = $"SIMPLE-AUD-{Guid.NewGuid():N}",
                Status = UnidadProductoStatus.Available,
                CreatedBy = Ids.AdminId,
                CreatedAt = DateTime.UtcNow
            },
            new UnidadProducto
            {
                ProductoVarianteId = Ids.SimpleVariantId,
                BodegaId = Ids.WarehouseId,
                SerialNumber = $"SIMPLE-AUD-{Guid.NewGuid():N}",
                Status = UnidadProductoStatus.Available,
                CreatedBy = Ids.AdminId,
                CreatedAt = DateTime.UtcNow.AddSeconds(1)
            });
        await sesion.Db.SaveChangesAsync();

        await using (var admin = ErpTestSession.Create(Ids.AdminId))
        {
            await admin.Auditorias.CreateAudit(new CreateAuditRequest
            {
                StartDate = DateTime.UtcNow,
                Type = AuditType.General,
                WarehouseId = Ids.WarehouseId,
                ProductId = Ids.SimpleProductBaseId,
                ResponsibleId = Ids.AdminId,
                SupervisorId = Ids.AdminId,
                Observations = "Auditoría de prueba",
                IncludeReservedUnits = false,
                _CreatorAuth0Id = Ids.AdminId
            }, CancellationToken.None);
        }

        var sku = (await sesion.Db.ProductoVariantes
            .AsNoTracking()
            .SingleAsync(v => v.Id == Ids.SimpleVariantId)).SKU!;

        // El lookup por SKU debe distinguir y verificar el bloqueo de auditoría.
        var lookup = await sesion.Ventas.LookupProductByBarcodeAsync(sku, Ids.WarehouseId);
        Assert.True(lookup.IsFailure);
        Assert.Contains("auditor", lookup.Error.Message, StringComparison.OrdinalIgnoreCase);

        var disponible = await sesion.Ventas.GetAvailableStockAsync(Ids.SimpleVariantId, Ids.WarehouseId);
        Assert.Equal(0, disponible);

        var catalogo = await sesion.Ventas.SearchProductsForPosAsync(null, null, Ids.WarehouseId, 50);
        Assert.True(catalogo.IsSuccess, catalogo.Error?.Message);
        var item = Assert.Single(catalogo.Value!, p => p.ProductoVarianteId == Ids.SimpleVariantId);
        Assert.Equal(0, item.AvailableStock);

        var stockAntes = await StockAsync(sesion, Ids.SimpleVariantId);
        var request = new CreateSaleRequest
        {
            ClientId = Ids.ClientId,
            WarehouseId = Ids.WarehouseId,
            StoreId = Ids.StoreId,
            PosTerminalId = Ids.TerminalId,
            PosShiftId = shiftId,
            PaymentMethod = PaymentMethod.Cash,
            PaymentAmount = 20_000m,
            CashReceived = 20_000m,
            _CreatorAuth0Id = Ids.Cashier1Id,
            Lines =
            [
                new SaleLineRequest
                {
                    ProductoVarianteId = Ids.SimpleVariantId,
                    SerialNumber = null,
                    Quantity = 1,
                    UnitPrice = 20_000m,
                    TaxRate = 0m
                }
            ]
        };

        var venta = await sesion.Ventas.CreateAsync(request);

        Assert.True(venta.IsFailure);
        Assert.Contains("auditor", venta.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(stockAntes, await StockAsync(sesion, Ids.SimpleVariantId));
    }

    [Fact]
    public async Task LookupYVentaPorSku_ConSerialesBloqueadosPorAuditoria_EsRechazada()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var shiftId = await AbrirTurnoAsync(sesion, 100_000m);

        await using (var admin = ErpTestSession.Create(Ids.AdminId))
        {
            await admin.Auditorias.CreateAudit(new CreateAuditRequest
            {
                StartDate = DateTime.UtcNow,
                Type = AuditType.General,
                WarehouseId = Ids.WarehouseId,
                ProductId = Ids.SerialProductBaseId,
                ResponsibleId = Ids.AdminId,
                SupervisorId = Ids.AdminId,
                Observations = "Auditoría de prueba",
                IncludeReservedUnits = false,
                _CreatorAuth0Id = Ids.AdminId
            }, CancellationToken.None);
        }

        var sku = (await sesion.Db.ProductoVariantes
            .AsNoTracking()
            .SingleAsync(v => v.Id == Ids.SerialVariantId)).SKU!;

        var lookupPorSku = await sesion.Ventas.LookupProductByBarcodeAsync(sku, Ids.WarehouseId);
        Assert.True(lookupPorSku.IsFailure);
        Assert.Contains("auditor", lookupPorSku.Error.Message, StringComparison.OrdinalIgnoreCase);

        var lookupPorSerial = await sesion.Ventas.LookupProductByBarcodeAsync(
            Ids.SerialNumbers[0], Ids.WarehouseId);
        Assert.True(lookupPorSerial.IsFailure);
        Assert.Contains("bloqueado", lookupPorSerial.Error.Message, StringComparison.OrdinalIgnoreCase);

        var disponible = await sesion.Ventas.GetAvailableStockAsync(Ids.SerialVariantId, Ids.WarehouseId);
        Assert.Equal(0, disponible);

        var ventaPorSku = await sesion.Ventas.CreateAsync(
            VentaSerializada(shiftId, quantity: 1, serial: null));
        Assert.True(ventaPorSku.IsFailure);

        var ventaPorSerial = await sesion.Ventas.CreateAsync(
            VentaSerializada(shiftId, quantity: 1, serial: Ids.SerialNumbers[0]));
        Assert.True(ventaPorSerial.IsFailure);
        Assert.Contains("bloqueado", ventaPorSerial.Error.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(5, await StockAsync(sesion, Ids.SerialVariantId));
    }

    private CreateSaleRequest VentaSerializada(int shiftId, int quantity, string? serial)
    {
        var total = 50_000m * quantity;
        return new CreateSaleRequest
        {
            ClientId = Ids.ClientId,
            WarehouseId = Ids.WarehouseId,
            StoreId = Ids.StoreId,
            PosTerminalId = Ids.TerminalId,
            PosShiftId = shiftId,
            PaymentMethod = PaymentMethod.Cash,
            PaymentAmount = total,
            CashReceived = total,
            _CreatorAuth0Id = Ids.Cashier1Id,
            Lines =
            [
                new SaleLineRequest
                {
                    ProductoVarianteId = Ids.SerialVariantId,
                    SerialNumber = serial,
                    Quantity = quantity,
                    UnitPrice = 50_000m,
                    TaxRate = 0m
                }
            ]
        };
    }

    private CreateSaleRequest VentaEfectivo(int shiftId, string serial) => new()
    {
        ClientId = Ids.ClientId,
        WarehouseId = Ids.WarehouseId,
        StoreId = Ids.StoreId,
        PosTerminalId = Ids.TerminalId,
        PosShiftId = shiftId == 0 ? null : shiftId,
        PaymentMethod = PaymentMethod.Cash,
        PaymentAmount = 50_000m,
        CashReceived = 60_000m,
        _CreatorAuth0Id = Ids.Cashier1Id,
        Lines =
        [
            new SaleLineRequest
            {
                ProductoVarianteId = Ids.SerialVariantId,
                SerialNumber = serial,
                UnitPrice = 50_000m,
                TaxRate = 0m
            }
        ]
    };

    private async Task<int> AbrirTurnoAsync(ErpTestSession sesion, decimal baseInicial)
    {
        return await sesion.Caja.OpenShiftAsync(new OpenShiftRequest
        {
            PosTerminalId = Ids.TerminalId,
            InitialCash = baseInicial
        }, sesion.UserId);
    }

    private async Task<int> StockAsync(ErpTestSession sesion, int varianteId)
        => await sesion.Db.WarehouseStock
            .AsNoTracking()
            .Where(s => s.WarehouseId == Ids.WarehouseId && s.ProductoVarianteId == varianteId)
            .Select(s => s.CurrentStock)
            .SingleAsync();
}
