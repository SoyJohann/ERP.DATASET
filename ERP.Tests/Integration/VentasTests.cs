using ERP.TRAN.CrossLayers.API.Inventario.UnidadProducto.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Requests;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Requests;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Sales;
using Microsoft.EntityFrameworkCore;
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
