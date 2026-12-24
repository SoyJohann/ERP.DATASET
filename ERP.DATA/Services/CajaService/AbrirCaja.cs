using ERP.TRAN.CrossLayers.API.Pos.Shifts.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Requests;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Sales;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.CajaService;

public partial class CajaManager
{
    public async Task<int> OpenShiftAsync(OpenShiftRequest request, int userId, CancellationToken cancellationToken = default)
    {
        // 0. Validar el request antes de tocar la base de datos.
        if (!request.ParametersAreValid(out var errors))
            throw new InvalidOperationException(errors);

        // 1. Validar que el usuario (cajero) no tenga ya un turno abierto en ninguna terminal.
        //    Si lo tiene, la UI debe redirigirlo al cierre de ese turno, incluso si es
        //    de un día anterior (regla: no se abre una caja nueva sin cerrar la anterior).
        var existingUserShift = await _context.PosShifts
            .Include(s => s.PosTerminal)
            .Include(s => s.Cajero)
            .FirstOrDefaultAsync(s => s.CajeroId == userId && s.Status == PosShiftStatus.Open, cancellationToken);

        if (existingUserShift != null)
        {
            var nombreCajero = NombreCajero(existingUserShift.Cajero);
            throw new PendingShiftClosureException(
                existingUserShift.Id,
                existingUserShift.PosTerminalId,
                existingUserShift.PosTerminal?.Name ?? $"Caja #{existingUserShift.PosTerminalId}",
                nombreCajero,
                existingUserShift.OpenedAt,
                isOwnShift: true,
                message: $"Ya tiene un turno abierto (Turno #{existingUserShift.Id} en " +
                         $"'{existingUserShift.PosTerminal?.Name}') desde el " +
                         $"{existingUserShift.OpenedAt.ToLocalTime():dd/MM/yyyy HH:mm}. " +
                         "Debe realizar el arqueo y cerrarlo antes de abrir una nueva caja.");
        }

        // 2. Validar que la terminal física exista y esté activa.
        var terminal = await _context.PosTerminals
            .FirstOrDefaultAsync(t => t.Id == request.PosTerminalId, cancellationToken);

        if (terminal == null)
        {
            throw new InvalidOperationException("La terminal de caja seleccionada no existe en el sistema.");
        }

        if (!terminal.IsActive)
        {
            throw new InvalidOperationException($"La terminal '{terminal.Name}' se encuentra inactiva y no puede operar.");
        }

        // 3. Validar que la terminal no tenga un turno abierto. Si lo tiene (del mismo
        //    cajero o de otro, del día actual o de un día anterior), NO se abre una caja
        //    nueva: se devuelve el turno pendiente para que la UI redirija a su cierre.
        var activeTerminalShift = await _context.PosShifts
            .Include(s => s.Cajero)
            .FirstOrDefaultAsync(s => s.PosTerminalId == request.PosTerminalId && s.Status == PosShiftStatus.Open, cancellationToken);

        if (activeTerminalShift != null)
        {
            var nombreCajero = NombreCajero(activeTerminalShift.Cajero);
            var esDelMismoUsuario = activeTerminalShift.CajeroId == userId;
            var notaDia = activeTerminalShift.OpenedAt.Date < DateTime.UtcNow.Date
                ? " y no fue cerrado el día anterior"
                : string.Empty;

            throw new PendingShiftClosureException(
                activeTerminalShift.Id,
                activeTerminalShift.PosTerminalId,
                terminal.Name,
                nombreCajero,
                activeTerminalShift.OpenedAt,
                isOwnShift: esDelMismoUsuario,
                message: esDelMismoUsuario
                    ? $"La terminal '{terminal.Name}' tiene su turno #{activeTerminalShift.Id} abierto{notaDia}. " +
                      "Debe cerrarlo antes de abrir una nueva caja."
                    : $"La terminal '{terminal.Name}' tiene el turno #{activeTerminalShift.Id} del cajero " +
                      $"{nombreCajero} abierto{notaDia}. Cierre ese turno anterior antes de abrir una nueva caja.");
        }

        // 4. Crear la nueva entidad de turno asociada al cajero real.
        var nuevoTurno = new PosShift
        {
            PosTerminalId = request.PosTerminalId,
            CajeroId = userId,
            OpenedAt = DateTime.UtcNow,
            InitialCash = request.InitialCash,
            Status = PosShiftStatus.Open,
            Notes = request.Notes,
            CashSales = 0,
            CardSales = 0,
            TransferSales = 0,
            CreditSales = 0,
            CashWithdrawals = 0,
            CashAdditions = 0,
            TotalExpectedCash = request.InitialCash,
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
        };

        _context.PosShifts.Add(nuevoTurno);
        await _context.SaveChangesAsync(cancellationToken);

        return nuevoTurno.Id;
    }

    private static string NombreCajero(ERP.TRAN.CrossLayers.Core.Agreggates.Traceability.Usuario? cajero)
    {
        if (cajero is null)
            return "Cajero desconocido";

        var nombre = $"{cajero.PrimerNombre} {cajero.PrimerAPellido}".Trim();
        return string.IsNullOrWhiteSpace(nombre) ? $"Usuario #{cajero.Id}" : nombre;
    }
}
