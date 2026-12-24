namespace ERP.DATA.Services.CajaService;

/// <summary>
/// Se lanza cuando un cajero intenta abrir una caja y existe un turno anterior
/// que todavía no fue cerrado (del mismo cajero o de otro cajero en la misma terminal).
///
/// La UI debe usar estos datos para redirigir al arqueo/cierre del turno pendiente
/// en lugar de limitarse a mostrar un error.
/// </summary>
public sealed class PendingShiftClosureException : InvalidOperationException
{
    public PendingShiftClosureException(
        int pendingShiftId,
        int posTerminalId,
        string terminalName,
        string cashierName,
        DateTime openedAt,
        bool isOwnShift,
        string message)
        : base(message)
    {
        PendingShiftId = pendingShiftId;
        PosTerminalId = posTerminalId;
        TerminalName = terminalName;
        CashierName = cashierName;
        OpenedAt = openedAt;
        IsOwnShift = isOwnShift;
        IsFromPreviousDay = openedAt.Date < DateTime.UtcNow.Date;
    }

    /// <summary>Turno que debe cerrarse antes de poder abrir una nueva caja.</summary>
    public int PendingShiftId { get; }

    public int PosTerminalId { get; }

    public string TerminalName { get; }

    public string CashierName { get; }

    public DateTime OpenedAt { get; }

    /// <summary>True si el turno pendiente pertenece al mismo usuario que intenta abrir.</summary>
    public bool IsOwnShift { get; }

    /// <summary>True si el turno quedó abierto de un día anterior.</summary>
    public bool IsFromPreviousDay { get; }
}
