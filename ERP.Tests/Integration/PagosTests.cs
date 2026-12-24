using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Requests;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Requests;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Requests;
using ERP.TRAN.CrossLayers.Core.Utilities.Base.Enums;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ERP.Tests.Integration;

public class PagosTests : IntegrationTestBase
{
    [Fact]
    public async Task PagoConMetodoCredito_EsRechazadoYNoMarcaLaVentaComoPagada()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var ventaId = await CrearVentaACreditoAsync(sesion);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sesion.Pagos.AddPayment(new AddPaymentRequest
            {
                SaleId = ventaId,
                Amount = 50_000m,
                Method = PaymentMethod.Credit,
                _CreatorId = Ids.Cashier1Id
            }, CancellationToken.None));

        Assert.Contains("cuenta por cobrar", ex.Message);

        var venta = await sesion.Db.Sales.AsNoTracking().SingleAsync(s => s.Id == ventaId);
        Assert.Equal(PaymentStatus.Pending, venta.PaymentStatus);

        var pagosAplicados = await sesion.Db.SalePayments
            .AsNoTracking()
            .CountAsync(p => p.SaleId == ventaId && p.Amount > 0);
        Assert.Equal(0, pagosAplicados);
    }

    [Fact]
    public async Task PagoParcialYLuegoTotal_ActualizaEstadoDeLaVenta()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var ventaId = await CrearVentaACreditoAsync(sesion);
        var turnoId = await AbrirTurnoAsync(sesion);

        var parcial = await sesion.Pagos.AddPayment(new AddPaymentRequest
        {
            SaleId = ventaId,
            Amount = 20_000m,
            Method = PaymentMethod.Cash,
            _CreatorId = Ids.Cashier1Id
        }, CancellationToken.None);

        Assert.Equal(20_000m, parcial.TotalPaid);
        Assert.Equal(30_000m, parcial.Balance);
        Assert.Equal(PaymentStatus.Partial.GetDisplayName(), parcial.PaymentStatus);

        var total = await sesion.Pagos.AddPayment(new AddPaymentRequest
        {
            SaleId = ventaId,
            Amount = 30_000m,
            Method = PaymentMethod.Cash,
            _CreatorId = Ids.Cashier1Id
        }, CancellationToken.None);

        Assert.Equal(50_000m, total.TotalPaid);
        Assert.Equal(0m, total.Balance);
        Assert.Equal(PaymentStatus.Paid.GetDisplayName(), total.PaymentStatus);

        var venta = await sesion.Db.Sales.AsNoTracking().SingleAsync(s => s.Id == ventaId);
        Assert.Equal(PaymentStatus.Paid, venta.PaymentStatus);

        var turno = await sesion.Db.PosShifts.AsNoTracking().SingleAsync(s => s.Id == turnoId);
        Assert.Equal(50_000m, turno.CashCollections);
        Assert.Equal(50_000m, turno.TotalExpectedCash);
        Assert.Equal(0m, turno.CashSales);
    }

    [Fact]
    public async Task Idempotencia_MismaClaveNoDuplicaElPago()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var ventaId = await CrearVentaACreditoAsync(sesion);

        const string clave = "pago-idempotente-001";

        AddPaymentRequest Pago() => new()
        {
            SaleId = ventaId,
            Amount = 20_000m,
            Method = PaymentMethod.BankTransfer,
            Reference = "TRANSF-001",
            IdempotencyKey = clave,
            _CreatorId = Ids.Cashier1Id
        };

        var primero = await sesion.Pagos.AddPayment(Pago(), CancellationToken.None);
        var segundo = await sesion.Pagos.AddPayment(Pago(), CancellationToken.None);

        Assert.Equal(20_000m, primero.TotalPaid);
        Assert.Equal(20_000m, segundo.TotalPaid);
        Assert.Equal(30_000m, segundo.Balance);

        var registrados = await sesion.Db.SalePayments
            .AsNoTracking()
            .CountAsync(p => p.SaleId == ventaId && p.IdempotencyKey == clave);

        Assert.Equal(1, registrados);
    }

    [Fact]
    public async Task PagoConTarjeta_SinReferencia_EsRechazado()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var ventaId = await CrearVentaACreditoAsync(sesion);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sesion.Pagos.AddPayment(new AddPaymentRequest
            {
                SaleId = ventaId,
                Amount = 10_000m,
                Method = PaymentMethod.CreditCard,
                _CreatorId = Ids.Cashier1Id
            }, CancellationToken.None));

        Assert.Contains("requiere referencia", ex.Message);
    }

    [Fact]
    public async Task PagoNoEfectivo_MayorAlSaldo_EsRechazado()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var ventaId = await CrearVentaACreditoAsync(sesion);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sesion.Pagos.AddPayment(new AddPaymentRequest
            {
                SaleId = ventaId,
                Amount = 60_000m,
                Method = PaymentMethod.Nequi,
                Reference = "NEQUI-001",
                _CreatorId = Ids.Cashier1Id
            }, CancellationToken.None));

        Assert.Contains("excede el saldo", ex.Message);
    }

    [Fact]
    public async Task PagoEnEfectivo_MayorAlSaldo_AplicaLoSoloHastaElSaldo()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var ventaId = await CrearVentaACreditoAsync(sesion);
        var turnoId = await AbrirTurnoAsync(sesion);

        var resumen = await sesion.Pagos.AddPayment(new AddPaymentRequest
        {
            SaleId = ventaId,
            Amount = 60_000m,
            CashReceived = 60_000m,
            Method = PaymentMethod.Cash,
            _CreatorId = Ids.Cashier1Id
        }, CancellationToken.None);

        Assert.Equal(50_000m, resumen.TotalPaid);
        Assert.Equal(0m, resumen.Balance);
        Assert.Equal(PaymentStatus.Paid.GetDisplayName(), resumen.PaymentStatus);

        var pagos = await sesion.Db.SalePayments
            .AsNoTracking()
            .Where(p => p.SaleId == ventaId && p.Amount > 0)
            .ToListAsync();

        var pago = Assert.Single(pagos);
        Assert.Equal(50_000m, pago.Amount);
        Assert.Equal(60_000m, pago.CashReceived);
        Assert.Equal(10_000m, pago.ChangeGiven);
        Assert.Equal(turnoId, pago.PosShiftId);
        Assert.False(pago.IsInitial);

        var turno = await sesion.Db.PosShifts.AsNoTracking().SingleAsync(s => s.Id == turnoId);
        Assert.Equal(50_000m, turno.CashCollections);
        Assert.Equal(50_000m, turno.TotalExpectedCash);
        Assert.Equal(0m, turno.CashSales);
    }

    private async Task<int> AbrirTurnoAsync(ErpTestSession sesion)
        => await sesion.Caja.OpenShiftAsync(new OpenShiftRequest
        {
            PosTerminalId = Ids.TerminalId,
            InitialCash = 0m
        }, sesion.UserId);

    private async Task<int> CrearVentaACreditoAsync(ErpTestSession sesion)
    {
        var venta = await sesion.Ventas.CreateAsync(new CreateSaleRequest
        {
            ClientId = Ids.ClientId,
            WarehouseId = Ids.WarehouseId,
            StoreId = Ids.StoreId,
            PaymentMethod = PaymentMethod.Credit,
            PaymentAmount = 0m,
            _CreatorAuth0Id = sesion.UserId,
            Lines =
            [
                new SaleLineRequest
                {
                    ProductoVarianteId = Ids.SerialVariantId,
                    SerialNumber = Ids.SerialNumbers[0],
                    UnitPrice = 50_000m,
                    TaxRate = 0m
                }
            ]
        });

        Assert.True(venta.IsSuccess, venta.Error.Message);
        return venta.Value.Id;
    }
}
