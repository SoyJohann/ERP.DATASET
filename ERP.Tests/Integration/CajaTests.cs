using ERP.DATA.Services.CajaService;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Requests;
using ERP.TRAN.CrossLayers.API.Users.Enums;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ERP.Tests.Integration;

/// <summary>
/// Reglas de apertura/cierre de caja:
/// - Un cajero no puede abrir un segundo turno.
/// - Una terminal con turno abierto no se puede reutilizar hasta cerrarlo.
/// - Si el turno quedó abierto de un día anterior (o lo dejó otro cajero),
///   la apertura se redirige al cierre de ese turno pendiente.
/// </summary>
public class CajaTests : IntegrationTestBase
{
    [Fact]
    public async Task Apertura_Cierre_YReapertura_FuncionanParaElMismoCajero()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);

        var primerTurno = await AbrirAsync(sesion, 50_000m);
        Assert.True(primerTurno > 0);

        var cierre = await sesion.Caja.CierreCaja(new CloseShiftRequest
        {
            PosShiftId = primerTurno,
            ActualCash = 50_000m,
            Notes = "Cierre normal"
        }, Ids.Cashier1Id, CancellationToken.None);

        Assert.Equal(PosShiftStatus.Closed, cierre.Status);

        var segundoTurno = await AbrirAsync(sesion, 80_000m);

        Assert.NotEqual(primerTurno, segundoTurno);
        Assert.Equal(PosShiftStatus.Open, await EstadoTurnoAsync(sesion, segundoTurno));
    }

    [Fact]
    public async Task MismoCajero_NoPuedeAbrirDosTurnosSimultaneos()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);

        var turno = await AbrirAsync(sesion, 50_000m);

        var ex = await Assert.ThrowsAsync<PendingShiftClosureException>(() => AbrirAsync(sesion, 20_000m));

        Assert.Equal(turno, ex.PendingShiftId);
        Assert.True(ex.IsOwnShift);
        Assert.False(ex.IsFromPreviousDay);
        Assert.Contains("cerrarlo", ex.Message, StringComparison.OrdinalIgnoreCase);

        // No debe haberse creado un segundo turno.
        Assert.Equal(1, await sesion.Db.PosShifts.CountAsync(s => s.CajeroId == Ids.Cashier1Id));
    }

    [Fact]
    public async Task OtroCajero_EsRedirigidoACerrarElTurnoDeLaTerminal()
    {
        await using var sesionA = ErpTestSession.Create(Ids.Cashier1Id);
        await using var sesionB = ErpTestSession.Create(Ids.Cashier2Id);

        var turnoA = await AbrirAsync(sesionA, 50_000m);

        // B ve la terminal ocupada y el turno pendiente, con datos para el modal de cierre.
        var terminales = await sesionB.Caja.GetAvailableTerminalsForUserAsync(Ids.Cashier2Id, UserRole.Cashier);
        var terminal = Assert.Single(terminales, t => t.Id == Ids.TerminalId);
        Assert.True(terminal.HasActiveShift);
        Assert.Equal(turnoA, terminal.ActiveShiftId);
        Assert.False(string.IsNullOrWhiteSpace(terminal.ActiveCashierName));

        var abiertos = await sesionB.Caja.ListOpenShiftsAsync();
        Assert.Contains(abiertos, s => s.ShiftId == turnoA);

        // B intenta abrir la misma caja: se le devuelve el turno de A para cerrarlo.
        var ex = await Assert.ThrowsAsync<PendingShiftClosureException>(() => AbrirAsync(sesionB, 30_000m));

        Assert.Equal(turnoA, ex.PendingShiftId);
        Assert.False(ex.IsOwnShift);
        Assert.Contains("Cierre ese turno anterior", ex.Message);
        Assert.Contains("Cajero Uno", ex.CashierName);

        // No se creó un turno de B.
        Assert.Equal(0, await sesionB.Db.PosShifts.CountAsync(s => s.CajeroId == Ids.Cashier2Id));

        // B cierra el turno de A (arqueo de cambio de turno) y queda registrado quién cerró.
        var cierre = await sesionB.Caja.CierreCaja(new CloseShiftRequest
        {
            PosShiftId = turnoA,
            ActualCash = 50_000m,
            Notes = "Cierre por cambio de cajero"
        }, Ids.Cashier2Id, CancellationToken.None);

        Assert.Equal(PosShiftStatus.Closed, cierre.Status);
        Assert.Contains("Cierre realizado por", cierre.Notes);

        var turnoCerrado = await sesionB.Db.PosShifts.AsNoTracking().SingleAsync(s => s.Id == turnoA);
        Assert.Equal(Ids.Cashier2Id, turnoCerrado.UpdatedBy);
        Assert.NotNull(turnoCerrado.ClosedAt);

        // Ahora B sí puede abrir la caja.
        var turnoB = await AbrirAsync(sesionB, 30_000m);
        Assert.Equal(PosShiftStatus.Open, await EstadoTurnoAsync(sesionB, turnoB));
        Assert.Equal(Ids.Cashier2Id, (await sesionB.Db.PosShifts.AsNoTracking().SingleAsync(s => s.Id == turnoB)).CajeroId);

        var terminalesLibres = await sesionB.Caja.GetAvailableTerminalsForUserAsync(Ids.Cashier2Id, UserRole.Cashier);
        Assert.True(Assert.Single(terminalesLibres, t => t.Id == Ids.TerminalId).HasActiveShift);
        Assert.Equal(turnoB, Assert.Single(terminalesLibres, t => t.Id == Ids.TerminalId).ActiveShiftId);
    }

    [Fact]
    public async Task OtroCajero_PuedeAbrirSuPropiaCajaSinCerrarLaAjena()
    {
        await using var sesionA = ErpTestSession.Create(Ids.Cashier1Id);
        await using var sesionB = ErpTestSession.Create(Ids.Cashier2Id);

        var turnoA = await AbrirAsync(sesionA, 50_000m, Ids.TerminalId);

        // B tiene asignada otra caja: puede abrirla sin verse obligado a cerrar la de A.
        var turnoB = await AbrirAsync(sesionB, 30_000m, Ids.Terminal2Id);

        Assert.Equal(PosShiftStatus.Open, await EstadoTurnoAsync(sesionA, turnoA));
        Assert.Equal(PosShiftStatus.Open, await EstadoTurnoAsync(sesionB, turnoB));

        // La alerta sigue visible (opcional): ambos turnos aparecen como pendientes.
        var abiertos = await sesionB.Caja.ListOpenShiftsAsync();
        Assert.Contains(abiertos, s => s.ShiftId == turnoA);
        Assert.Contains(abiertos, s => s.ShiftId == turnoB);

        // La terminal de A sigue marcada como ocupada para B, pero la de B está disponible para B.
        var terminales = await sesionB.Caja.GetAvailableTerminalsForUserAsync(Ids.Cashier2Id, UserRole.Cashier);
        var terminalA = Assert.Single(terminales, t => t.Id == Ids.TerminalId);
        var terminalB = Assert.Single(terminales, t => t.Id == Ids.Terminal2Id);
        Assert.True(terminalA.HasActiveShift);
        Assert.Equal(turnoA, terminalA.ActiveShiftId);
        Assert.True(terminalB.HasActiveShift);
        Assert.Equal(turnoB, terminalB.ActiveShiftId);
    }

    [Fact]
    public async Task TurnoDeDiaAnterior_BloqueaAmbosCajerosHastaCerrarlo()
    {
        await using var sesionA = ErpTestSession.Create(Ids.Cashier1Id);
        await using var sesionB = ErpTestSession.Create(Ids.Cashier2Id);

        var turnoAyer = await AbrirAsync(sesionA, 100_000m);
        await RetrasarTurnoAsync(sesionA, turnoAyer, DateTime.UtcNow.Date.AddDays(-1).AddHours(8));

        // El mismo cajero tampoco puede abrir un turno nuevo sin cerrar el anterior.
        var exPropio = await Assert.ThrowsAsync<PendingShiftClosureException>(() => AbrirAsync(sesionA, 40_000m));
        Assert.Equal(turnoAyer, exPropio.PendingShiftId);
        Assert.True(exPropio.IsOwnShift);
        Assert.True(exPropio.IsFromPreviousDay);
        Assert.Contains("arqueo", exPropio.Message, StringComparison.OrdinalIgnoreCase);

        // Otro cajero es redirigido al cierre del turno pendiente.
        var exAjeno = await Assert.ThrowsAsync<PendingShiftClosureException>(() => AbrirAsync(sesionB, 40_000m));
        Assert.Equal(turnoAyer, exAjeno.PendingShiftId);
        Assert.False(exAjeno.IsOwnShift);
        Assert.True(exAjeno.IsFromPreviousDay);
        Assert.Contains("Cierre ese turno anterior", exAjeno.Message);

        var cierre = await sesionB.Caja.CierreCaja(new CloseShiftRequest
        {
            PosShiftId = turnoAyer,
            ActualCash = 100_000m,
            Notes = "Cierre de turno del día anterior"
        }, Ids.Cashier2Id, CancellationToken.None);

        Assert.Equal(PosShiftStatus.Closed, cierre.Status);

        var nuevoTurno = await AbrirAsync(sesionB, 40_000m);
        Assert.Equal(PosShiftStatus.Open, await EstadoTurnoAsync(sesionB, nuevoTurno));
    }

    [Fact]
    public async Task CerrarTurnoYaCerrado_EsRechazado()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);
        var turno = await AbrirAsync(sesion, 50_000m);

        await sesion.Caja.CierreCaja(new CloseShiftRequest
        {
            PosShiftId = turno,
            ActualCash = 50_000m
        }, Ids.Cashier1Id, CancellationToken.None);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sesion.Caja.CierreCaja(new CloseShiftRequest
            {
                PosShiftId = turno,
                ActualCash = 50_000m
            }, Ids.Cashier1Id, CancellationToken.None));

        Assert.Contains("cerrad", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Apertura_EnTerminalInexistente_EsRechazada()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sesion.Caja.OpenShiftAsync(new OpenShiftRequest
            {
                PosTerminalId = 999_999,
                InitialCash = 10_000m
            }, Ids.Cashier1Id, CancellationToken.None));

        Assert.Contains("no existe", ex.Message);
    }

    [Fact]
    public async Task Apertura_ConBaseNegativa_EsRechazada()
    {
        await using var sesion = ErpTestSession.Create(Ids.Cashier1Id);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sesion.Caja.OpenShiftAsync(new OpenShiftRequest
            {
                PosTerminalId = Ids.TerminalId,
                InitialCash = -1m
            }, Ids.Cashier1Id, CancellationToken.None));

        Assert.Contains("negativa", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private Task<int> AbrirAsync(ErpTestSession sesion, decimal baseInicial, int? terminalId = null)
        => sesion.Caja.OpenShiftAsync(new OpenShiftRequest
        {
            PosTerminalId = terminalId ?? Ids.TerminalId,
            InitialCash = baseInicial
        }, sesion.UserId);

    private static Task<PosShiftStatus> EstadoTurnoAsync(ErpTestSession sesion, int shiftId)
        => sesion.Db.PosShifts
            .AsNoTracking()
            .Where(s => s.Id == shiftId)
            .Select(s => s.Status)
            .SingleAsync();

    private static async Task RetrasarTurnoAsync(ErpTestSession sesion, int shiftId, DateTime openedAt)
    {
        sesion.Db.ChangeTracker.Clear();
        await sesion.Db.Database.ExecuteSqlRawAsync(
            "UPDATE \"PosShifts\" SET \"OpenedAt\" = {0} WHERE \"Id\" = {1}",
            openedAt, shiftId);
    }
}
