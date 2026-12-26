using ERP.TRAN.CrossLayers.API.Base.ResultPattern;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Enums;
using ERP.TRAN.CrossLayers.API.Reportes.Requests;
using ERP.TRAN.CrossLayers.API.Reportes.Responses;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.ReportesService;

public partial class ReportesService
{
    public async Task<Result<ReporteVentasPorDiaCajaTiendaDto>> ObtenerReporteVentasPorDiaCajaTiendaAsync(
        ReporteVentasPorDiaCajaTiendaRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var ahora = DateTime.UtcNow;
            var query = _context.PosShifts.AsNoTracking().AsQueryable();

            var tieneInicio = request.FechaInicio.HasValue;
            var tieneFin = request.FechaFin.HasValue;

            if (tieneInicio || tieneFin)
            {
                var inicio = tieneInicio ? ToUtc(request.FechaInicio!.Value) : DateTime.MinValue;
                DateTime? fin = null;
                var finExclusivo = false;

                if (tieneFin)
                {
                    var finOriginal = request.FechaFin!.Value;
                    fin = ToUtc(finOriginal);

                    // Si llega solo la fecha (00:00), incluir el día completo.
                    if (finOriginal.TimeOfDay == TimeSpan.Zero)
                    {
                        fin = fin.Value.AddDays(1);
                        finExclusivo = true;
                    }
                }

                // El turno se incluye si su ventana operativa se cruza con el rango:
                // desde su apertura hasta su cierre (o "ahora" si sigue abierto).
                query = query.Where(s =>
                    (!tieneFin || (finExclusivo ? s.OpenedAt < fin : s.OpenedAt <= fin)) &&
                    (!tieneInicio || (s.ClosedAt ?? ahora) >= inicio));
            }

            if (request.StoreId.HasValue && request.StoreId.Value > 0)
            {
                var storeId = request.StoreId.Value;
                query = query.Where(s => s.PosTerminal.StoreId == storeId);
            }

            var rows = await query
                .OrderByDescending(s => s.OpenedAt)
                .ThenByDescending(s => s.Id)
                .Select(s => new
                {
                    s.Id,
                    s.OpenedAt,
                    s.ClosedAt,
                    s.PosTerminalId,
                    TerminalNombre = s.PosTerminal.Name,
                    TerminalCode = s.PosTerminal.Code,
                    StoreNombre = s.PosTerminal.Store.Name,
                    CajeroNombre = (s.Cajero.PrimerNombre + " " + s.Cajero.PrimerAPellido).Trim(),
                    s.Status,
                    CantidadVentas = s.Sales.Count(sale => sale.Status == SaleStatus.Completed),
                    s.InitialCash,
                    s.CashSales,
                    s.CardSales,
                    s.TransferSales,
                    s.CreditSales,
                    s.CashCollections,
                    s.CashAdditions,
                    s.CashWithdrawals,
                    s.TotalExpectedCash,
                    s.ActualCash,
                    s.Difference
                })
                .ToListAsync(cancellationToken);

            var registros = rows.Select(r =>
            {
                var totalVentas = r.CashSales + r.CardSales + r.TransferSales + r.CreditSales;

                var estadoCuadre = r.Status == PosShiftStatus.Open
                    ? "Abierta"
                    : !r.Difference.HasValue
                        ? "Sin arqueo"
                        : r.Difference.Value == 0m
                            ? "Cuadrada"
                            : r.Difference.Value > 0m
                                ? "Sobrante"
                                : "Faltante";

                return new VentaPorDiaCajaTiendaItemDto(
                    PosShiftId: r.Id,
                    OpenedAt: r.OpenedAt,
                    ClosedAt: r.ClosedAt,
                    PosTerminalId: r.PosTerminalId,
                    TerminalNombre: r.TerminalNombre,
                    TerminalCode: r.TerminalCode,
                    StoreNombre: r.StoreNombre,
                    CajeroNombre: r.CajeroNombre,
                    EstadoTurno: r.Status,
                    CantidadVentas: r.CantidadVentas,
                    InitialCash: r.InitialCash,
                    CashSales: r.CashSales,
                    CardSales: r.CardSales,
                    TransferSales: r.TransferSales,
                    CreditSales: r.CreditSales,
                    CashCollections: r.CashCollections,
                    CashAdditions: r.CashAdditions,
                    CashWithdrawals: r.CashWithdrawals,
                    TotalVentas: totalVentas,
                    TotalEsperadoCierre: r.TotalExpectedCash,
                    EfectivoContado: r.ActualCash,
                    Diferencia: r.Difference,
                    EstadoCuadre: estadoCuadre
                );
            }).ToList();

            var cerrados = registros.Where(r => r.EstadoTurno == PosShiftStatus.Closed).ToList();

            var dto = new ReporteVentasPorDiaCajaTiendaDto(
                GranTotalVentas: registros.Sum(r => r.TotalVentas),
                TotalEsperadoCierre: registros.Sum(r => r.TotalEsperadoCierre),
                TotalEfectivoContado: cerrados.Where(r => r.EfectivoContado.HasValue).Sum(r => r.EfectivoContado!.Value),
                TotalDiferencia: cerrados.Where(r => r.Diferencia.HasValue).Sum(r => r.Diferencia!.Value),
                TotalTurnos: registros.Count,
                TurnosCuadrados: cerrados.Count(r => r.Diferencia == 0m),
                TurnosConSobrante: cerrados.Count(r => r.Diferencia > 0m),
                TurnosConFaltante: cerrados.Count(r => r.Diferencia < 0m),
                TurnosAbiertos: registros.Count(r => r.EstadoTurno == PosShiftStatus.Open),
                Registros: registros);

            return Result<ReporteVentasPorDiaCajaTiendaDto>.Success(dto);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al generar Reporte de Ventas y Cierres por Día, Caja y Tienda");
            return Result<ReporteVentasPorDiaCajaTiendaDto>.Failure(
                Error.Failure("Reporte.VentasPorDiaCajaTiendaError", ex.Message));
        }
    }

    private static DateTime ToUtc(DateTime date) => date.Kind switch
    {
        DateTimeKind.Utc => date,
        DateTimeKind.Local => date.ToUniversalTime(),
        _ => DateTime.SpecifyKind(date, DateTimeKind.Utc)
    };
}
