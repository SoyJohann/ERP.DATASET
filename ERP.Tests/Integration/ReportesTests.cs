using ERP.DATA.Services.ReportesService;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Requests;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Requests;
using ERP.TRAN.CrossLayers.API.Reportes.Requests;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ERP.Tests.Integration;

public class ReportesTests : IntegrationTestBase
{
    [Fact]
    public async Task VentasPorDiaCajaTienda_ExponeEsperadoCierreYCuadrePorTurno()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var reportes = new ReportesService(sesion.Db, NullLogger<ReportesService>.Instance);

        // Turno cerrado con faltante de $5.000.
        var turnoCerradoId = await sesion.Caja.OpenShiftAsync(new OpenShiftRequest
        {
            PosTerminalId = Ids.TerminalId,
            InitialCash = 100_000m
        }, sesion.UserId);

        var ventaCerrada = await sesion.Ventas.CreateAsync(VentaEfectivo(Ids.SerialNumbers[0], turnoCerradoId));
        Assert.True(ventaCerrada.IsSuccess, ventaCerrada.Error.Message);

        sesion.Db.ChangeTracker.Clear();

        var cierre = await sesion.Caja.CierreCaja(new CloseShiftRequest
        {
            PosShiftId = turnoCerradoId,
            ActualCash = 145_000m,
            Notes = "Arqueo con faltante"
        }, Ids.Cashier1Id, CancellationToken.None);

        Assert.Equal(150_000m, cierre.TotalExpectedCash);
        Assert.Equal(-5_000m, cierre.Difference);

        // Turno abierto con venta en efectivo: debe mostrar el estimado actual.
        var turnoAbiertoId = await sesion.Caja.OpenShiftAsync(new OpenShiftRequest
        {
            PosTerminalId = Ids.TerminalId,
            InitialCash = 20_000m
        }, sesion.UserId);

        var ventaAbierta = await sesion.Ventas.CreateAsync(VentaEfectivo(Ids.SerialNumbers[1], turnoAbiertoId));
        Assert.True(ventaAbierta.IsSuccess, ventaAbierta.Error.Message);

        var hoy = DateTime.UtcNow.Date;
        var resultado = await reportes.ObtenerReporteVentasPorDiaCajaTiendaAsync(
            new ReporteVentasPorDiaCajaTiendaRequest
            {
                FechaInicio = hoy.AddDays(-1),
                FechaFin = hoy.AddDays(1),
                StoreId = Ids.StoreId
            });

        Assert.True(resultado.IsSuccess, resultado.Error?.Message);
        var reporte = resultado.Value;

        Assert.Equal(2, reporte.TotalTurnos);
        Assert.Equal(1, reporte.TurnosConFaltante);
        Assert.Equal(1, reporte.TurnosAbiertos);
        Assert.Equal(0, reporte.TurnosCuadrados);
        Assert.Equal(100_000m, reporte.GranTotalVentas);
        Assert.Equal(220_000m, reporte.TotalEsperadoCierre);
        Assert.Equal(145_000m, reporte.TotalEfectivoContado);
        Assert.Equal(-5_000m, reporte.TotalDiferencia);

        var cerrado = Assert.Single(reporte.Registros, r => r.PosShiftId == turnoCerradoId);
        Assert.Equal(PosShiftStatus.Closed, cerrado.EstadoTurno);
        Assert.Equal("Faltante", cerrado.EstadoCuadre);
        Assert.False(string.IsNullOrWhiteSpace(cerrado.StoreNombre));
        Assert.Equal(Ids.TerminalId, cerrado.PosTerminalId);
        Assert.Equal(1, cerrado.CantidadVentas);
        Assert.Equal(50_000m, cerrado.CashSales);
        Assert.Equal(100_000m, cerrado.InitialCash);
        Assert.Equal(150_000m, cerrado.TotalEsperadoCierre);
        Assert.Equal(145_000m, cerrado.EfectivoContado);
        Assert.Equal(-5_000m, cerrado.Diferencia);

        var abierto = Assert.Single(reporte.Registros, r => r.PosShiftId == turnoAbiertoId);
        Assert.Equal(PosShiftStatus.Open, abierto.EstadoTurno);
        Assert.Equal("Abierta", abierto.EstadoCuadre);
        Assert.Equal(70_000m, abierto.TotalEsperadoCierre);
        Assert.Null(abierto.EfectivoContado);
        Assert.Null(abierto.Diferencia);

        // Un rango futuro no debe incluir turnos abiertos actuales.
        var futuro = await reportes.ObtenerReporteVentasPorDiaCajaTiendaAsync(
            new ReporteVentasPorDiaCajaTiendaRequest
            {
                FechaInicio = hoy.AddDays(2),
                FechaFin = hoy.AddDays(3),
                StoreId = Ids.StoreId
            });

        Assert.True(futuro.IsSuccess, futuro.Error?.Message);
        Assert.Empty(futuro.Value.Registros);

        // El filtro por sucursal excluye turnos de otra tienda.
        var otraTienda = await reportes.ObtenerReporteVentasPorDiaCajaTiendaAsync(
            new ReporteVentasPorDiaCajaTiendaRequest
            {
                FechaInicio = hoy.AddDays(-1),
                FechaFin = hoy.AddDays(1),
                StoreId = Ids.StoreId + 9999
            });

        Assert.True(otraTienda.IsSuccess, otraTienda.Error?.Message);
        Assert.Empty(otraTienda.Value.Registros);
    }

    private CreateSaleRequest VentaEfectivo(string serial, int shiftId) => new()
    {
        ClientId = Ids.ClientId,
        WarehouseId = Ids.WarehouseId,
        StoreId = Ids.StoreId,
        PosTerminalId = Ids.TerminalId,
        PosShiftId = shiftId,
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
}
