using ERP.TRAN.CrossLayers.API.Pos.Shifts.Enums;

namespace ERP.TRAN.CrossLayers.API.Reportes.Responses;

/// <summary>
/// Resumen de ventas y arqueos por día, tienda y caja física.
/// </summary>
public sealed record ReporteVentasPorDiaCajaTiendaDto(
    decimal GranTotalVentas,
    decimal TotalEsperadoCierre,
    decimal TotalEfectivoContado,
    decimal TotalDiferencia,
    int TotalTurnos,
    int TurnosCuadrados,
    int TurnosConSobrante,
    int TurnosConFaltante,
    int TurnosAbiertos,
    IReadOnlyList<VentaPorDiaCajaTiendaItemDto> Registros
);

/// <summary>
/// Fila de turno de caja con su desglose de ventas, efectivo esperado al cierre
/// y resultado del arqueo (cuadrada, sobrante, faltante o abierta).
/// </summary>
public sealed record VentaPorDiaCajaTiendaItemDto(
    int PosShiftId,
    DateTime OpenedAt,
    DateTime? ClosedAt,
    int PosTerminalId,
    string TerminalNombre,
    string TerminalCode,
    string StoreNombre,
    string CajeroNombre,
    PosShiftStatus EstadoTurno,
    int CantidadVentas,
    decimal InitialCash,
    decimal CashSales,
    decimal CardSales,
    decimal TransferSales,
    decimal CreditSales,
    decimal CashCollections,
    decimal CashAdditions,
    decimal CashWithdrawals,
    decimal TotalVentas,
    decimal TotalEsperadoCierre,
    decimal? EfectivoContado,
    decimal? Diferencia,
    string EstadoCuadre
);
