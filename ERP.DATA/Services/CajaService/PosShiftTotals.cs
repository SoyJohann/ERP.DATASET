using ERP.DATA.Repositories;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Enums;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Sales;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.CajaService;

/// <summary>
/// Centraliza la relación entre ventas y turnos de caja.
///
/// Reglas:
/// - Una venta del POS siempre debe quedar amarrada a un <see cref="PosShift"/> y a su
///   <see cref="PosTerminal"/> para que el cierre de caja, la auditoría y los reportes
///   por caja sean correctos.
/// - Los totales del turno se actualizan con SQL atómico para que dos cajeros vendiendo
///   al mismo tiempo no se pisen los acumulados.
/// - Al cerrar el turno se recalculan los totales desde las ventas y devoluciones
///   (fuente de verdad), no solo desde los acumulados.
/// </summary>
public static class PosShiftTotals
{
    /// <summary>
    /// Reparte una venta en los acumulados del turno según el método de pago.
    /// Para crédito se acumula el total de la venta (lo que queda por cobrar),
    /// no el abono inicial.
    /// </summary>
    public static (decimal Cash, decimal Card, decimal Transfer, decimal Credit) SplitSale(
        PaymentMethod method,
        decimal paymentAmount,
        decimal saleTotal)
    {
        return method switch
        {
            PaymentMethod.Cash => (paymentAmount, 0m, 0m, 0m),
            PaymentMethod.DebitCard or PaymentMethod.CreditCard => (0m, paymentAmount, 0m, 0m),
            PaymentMethod.BankTransfer or PaymentMethod.Nequi => (0m, 0m, paymentAmount, 0m),
            PaymentMethod.Credit => (0m, 0m, 0m, saleTotal),
            _ => (0m, 0m, 0m, 0m)
        };
    }

    /// <summary>
    /// Calcula el valor a devolver de una línea de venta de forma proporcional
    /// a la cantidad devuelta. Ej.: línea de 3 unidades por $300.000, devuelven 1 => $100.000.
    /// </summary>
    public static decimal CalculateRefundAmount(decimal lineTotal, int lineQuantity, int returnedQuantity)
    {
        if (lineQuantity <= 0 || returnedQuantity <= 0)
            return 0m;

        return Math.Round(lineTotal / lineQuantity * returnedQuantity, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Suma una venta a los acumulados del turno. Falla si el turno ya no está abierto
    /// (por ejemplo, si se cerró mientras se confirmaba la venta).
    /// </summary>
    public static async Task AddSaleAsync(
        MainDataContext context,
        int shiftId,
        PaymentMethod method,
        decimal paymentAmount,
        decimal saleTotal,
        CancellationToken cancellationToken = default)
    {
        var (cash, card, transfer, credit) = SplitSale(method, paymentAmount, saleTotal);
        var rows = await ApplyDeltaAsync(context, shiftId, cash, card, transfer, credit, cancellationToken);

        if (rows == 0)
            throw new InvalidOperationException(
                "El turno de caja ya no está abierto. No se puede registrar la venta; abra una caja nueva e intente de nuevo.");
    }

    /// <summary>
    /// Resta una devolución parcial de los acumulados del turno.
    /// Si el turno ya está cerrado no se modifica: el cierre histórico se conserva.
    /// </summary>
    public static async Task SubtractRefundAsync(
        MainDataContext context,
        int shiftId,
        Sale sale,
        decimal refundAmount,
        CancellationToken cancellationToken = default)
    {
        var (cash, card, transfer, credit) = SplitRefund(sale, refundAmount);
        await ApplyDeltaAsync(context, shiftId, -cash, -card, -transfer, -credit, cancellationToken);
    }

    /// <summary>
    /// Determina el turno que debe absorber una anulación o devolución:
    /// - Si el turno original sigue abierto, se ajusta ese mismo turno.
    /// - Si ya se cerró, se ajusta el turno abierto del usuario que procesa la devolución.
    /// - Si no hay turno abierto, no se ajusta ninguno (la devolución queda registrada igual).
    /// </summary>
    public static async Task<PosShift?> FindShiftToAdjustAsync(
        MainDataContext context,
        Sale sale,
        int userId,
        CancellationToken cancellationToken = default)
    {
        if (sale.PosShiftId is int shiftId)
        {
            var original = await context.PosShifts
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == shiftId && s.Status == PosShiftStatus.Open, cancellationToken);

            if (original is not null)
                return original;
        }

        return await context.PosShifts
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.CajeroId == userId && s.Status == PosShiftStatus.Open, cancellationToken);
    }

    /// <summary>
    /// Recalcula los acumulados del turno desde las ventas completadas y las
    /// devoluciones/anulaciones procesadas durante la ventana del turno.
    ///
    /// Se usa al cerrar la caja para que el arqueo no dependa de incrementos
    /// acumulados que se hayan podido perder.
    /// </summary>
    public static async Task RecalculateAsync(
        MainDataContext context,
        PosShift shift,
        DateTime? until,
        CancellationToken cancellationToken = default)
    {
        var sales = await context.Sales
            .AsNoTracking()
            .Include(s => s.Payments)
            .Where(s => s.PosShiftId == shift.Id && s.Status == SaleStatus.Completed)
            .ToListAsync(cancellationToken);

        decimal cash = 0m;
        decimal card = 0m;
        decimal transfer = 0m;
        decimal credit = 0m;

        foreach (var sale in sales)
        {
            var (saleCash, saleCard, saleTransfer, saleCredit) = SplitSale(sale);
            cash += saleCash;
            card += saleCard;
            transfer += saleTransfer;
            credit += saleCredit;
        }

        // Incluir devoluciones procesadas entre el cierre del turno anterior de la
        // misma terminal y la apertura de este turno, para que un reembolso hecho
        // con la caja cerrada no se pierda.
        var previousClosedAt = await context.PosShifts
            .AsNoTracking()
            .Where(s => s.PosTerminalId == shift.PosTerminalId
                        && s.Status == PosShiftStatus.Closed
                        && s.ClosedAt != null
                        && s.ClosedAt < shift.OpenedAt)
            .OrderByDescending(s => s.ClosedAt)
            .Select(s => s.ClosedAt)
            .FirstOrDefaultAsync(cancellationToken);

        var hasta = until ?? DateTime.UtcNow;

        var returnsQuery = context.SaleReturns
            .AsNoTracking()
            .Include(r => r.Sale)
                .ThenInclude(s => s!.Payments)
            .Where(r => r.CreatedAt <= hasta);

        // Si hubo un cierre anterior, el instante exacto del cierre ya quedó
        // contabilizado allí; para este turno se toma estrictamente después.
        returnsQuery = previousClosedAt is null
            ? returnsQuery.Where(r => r.CreatedAt >= shift.OpenedAt)
            : returnsQuery.Where(r => r.CreatedAt > previousClosedAt.Value);

        var returns = await returnsQuery.ToListAsync(cancellationToken);

        var lineIds = returns
            .Where(r => r.SaleLineItemId.HasValue)
            .Select(r => r.SaleLineItemId!.Value)
            .Distinct()
            .ToList();

        var lines = lineIds.Count == 0
            ? new Dictionary<int, SaleLineItem>()
            : await context.SaleLineItems
                .AsNoTracking()
                .Where(l => lineIds.Contains(l.Id))
                .ToDictionaryAsync(l => l.Id, cancellationToken);

        foreach (var ret in returns)
        {
            if (ret.Sale is null || ret.SaleLineItemId is null)
                continue;

            // Si la venta pertenece a este turno y fue anulada, la venta completa
            // ya quedó excluida del cálculo; no hay que restar sus devoluciones otra vez.
            if (ret.Sale.PosShiftId == shift.Id && ret.Sale.Status == SaleStatus.Cancelled)
                continue;

            if (!lines.TryGetValue(ret.SaleLineItemId.Value, out var line))
                continue;

            var refund = CalculateRefundAmount(line.LineTotal, line.Quantity, ret.Quantity);
            if (refund <= 0m)
                continue;

            var (refundCash, refundCard, refundTransfer, refundCredit) = SplitRefund(ret.Sale, refund);
            cash -= refundCash;
            card -= refundCard;
            transfer -= refundTransfer;
            credit -= refundCredit;
        }

        shift.CashSales = cash;
        shift.CardSales = card;
        shift.TransferSales = transfer;
        shift.CreditSales = credit;
        shift.TotalExpectedCash = shift.InitialCash + shift.CashSales + shift.CashAdditions - shift.CashWithdrawals;
    }

    private static (decimal Cash, decimal Card, decimal Transfer, decimal Credit) SplitSale(Sale sale)
    {
        // El POS actual crea un único pago por venta. Si en el futuro hay pagos
        // mixtos, se toma el de mayor valor como referencia.
        var payment = sale.Payments
            .OrderByDescending(p => p.Amount)
            .FirstOrDefault();

        if (payment is null)
            return (0m, 0m, 0m, 0m);

        return SplitSale(payment.Method, payment.Amount, sale.Total);
    }

    private static (decimal Cash, decimal Card, decimal Transfer, decimal Credit) SplitRefund(Sale sale, decimal refundAmount)
    {
        var payment = sale.Payments
            .OrderByDescending(p => p.Amount)
            .FirstOrDefault();

        if (payment is null)
            return (0m, 0m, 0m, 0m);

        return payment.Method switch
        {
            PaymentMethod.Cash => (refundAmount, 0m, 0m, 0m),
            PaymentMethod.DebitCard or PaymentMethod.CreditCard => (0m, refundAmount, 0m, 0m),
            PaymentMethod.BankTransfer or PaymentMethod.Nequi => (0m, 0m, refundAmount, 0m),
            PaymentMethod.Credit => (0m, 0m, 0m, refundAmount),
            _ => (0m, 0m, 0m, 0m)
        };
    }

    private static async Task<int> ApplyDeltaAsync(
        MainDataContext context,
        int shiftId,
        decimal cash,
        decimal card,
        decimal transfer,
        decimal credit,
        CancellationToken cancellationToken)
    {
        // SQL atómico: evita que dos ventas concurrentes se pisen los acumulados.
        // El WHERE Status = Open evita modificar un turno que ya fue cerrado.
        return await context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "PosShifts"
            SET "CashSales" = "CashSales" + {cash},
                "CardSales" = "CardSales" + {card},
                "TransferSales" = "TransferSales" + {transfer},
                "CreditSales" = "CreditSales" + {credit},
                "TotalExpectedCash" = "InitialCash" + ("CashSales" + {cash}) + "CashAdditions" - "CashWithdrawals"
            WHERE "Id" = {shiftId} AND "Status" = {(int)PosShiftStatus.Open}
            """, cancellationToken);
    }
}
