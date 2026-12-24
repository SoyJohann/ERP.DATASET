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
