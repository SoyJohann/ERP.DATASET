using ERP.DATA.Services.CajaService;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Requests;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Responses;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Enums;
using ERP.TRAN.CrossLayers.Core.Agreggates.Payments;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Sales;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ERP.DATA.Services.VentasService.Payments;

public partial class PaymentsService
{
    private const string IndiceIdempotencia = "IX_SalePayments_SaleId_IdempotencyKey";
    private static readonly TimeZoneInfo ColombiaTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("America/Bogota");

    public async Task<SalePaymentsSummaryDto> AddPayment(AddPaymentRequest request, CancellationToken cancellationToken = default)
    {
        if (!request.ParametersAreValid(out var errors))
            throw new InvalidOperationException(errors);

        // Una venta a crédito es una cuenta por cobrar; el abono se registra cuando
        // el cliente realmente paga, con su método (efectivo, tarjeta, etc.).
        if (request.Method == PaymentMethod.Credit)
            throw new InvalidOperationException("La venta a crédito se registra como cuenta por cobrar, no como pago.");

        var requiereReferencia = request.Method is
            PaymentMethod.CreditCard or PaymentMethod.DebitCard
            or PaymentMethod.BankTransfer or PaymentMethod.Nequi;

        if (requiereReferencia && string.IsNullOrWhiteSpace(request.Reference))
            throw new InvalidOperationException("Este método de pago requiere referencia.");

        var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? null
            : request.IdempotencyKey.Trim();

        if (idempotencyKey is not null && idempotencyKey.Length > 100)
            throw new InvalidOperationException("La clave de idempotencia no puede superar 100 caracteres.");

        var esEfectivo = request.Method == PaymentMethod.Cash;
        var nowUtc = DateTime.UtcNow;
        var paidAt = esEfectivo
            ? nowUtc
            : request.PaidAt.HasValue
                ? ToUtcFromColombia(request.PaidAt.Value)
                : nowUtc;

        if (!esEfectivo && paidAt > nowUtc.AddMinutes(5))
            throw new InvalidOperationException("La fecha de pago no puede ser futura.");

        // Idempotencia: si la misma operación ya se registró, devolvemos el estado actual
        // en lugar de crear otro pago.
        if (idempotencyKey is not null)
        {
            var yaRegistrado = await context.SalePayments.AnyAsync(
                p => p.SaleId == request.SaleId && p.IdempotencyKey == idempotencyKey,
                cancellationToken);

            if (yaRegistrado)
                return await GetBySaleId(request.SaleId, cancellationToken);
        }

        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            var turno = await context.PosShifts
                .FirstOrDefaultAsync(s => s.CajeroId == request._CreatorId && s.Status == PosShiftStatus.Open,
                    cancellationToken);

            if (esEfectivo && turno is null)
                throw new InvalidOperationException(
                    "Para registrar un abono en efectivo debe tener un turno de caja abierto.");

            var sale = await context.Sales
                .Include(s => s.Payments)
                .FirstOrDefaultAsync(s => s.Id == request.SaleId, cancellationToken)
                ?? throw new InvalidOperationException($"Venta {request.SaleId} no encontrada.");

            if (sale.PaymentStatus == PaymentStatus.Cancelled)
                throw new InvalidOperationException("No se pueden registrar pagos sobre una venta anulada.");

            var totalPaidBefore = sale.Payments
                .Where(p => p.Method != PaymentMethod.Credit)
                .Sum(p => p.Amount);
            var balance = sale.Total - totalPaidBefore;
            if (balance <= 0)
                throw new InvalidOperationException("La venta ya se encuentra pagada.");

            // Solo el efectivo puede exceder el saldo (la diferencia es el cambio).
            if (!esEfectivo && request.Amount > balance)
                throw new InvalidOperationException("El pago excede el saldo de la venta.");

            var amount = Math.Min(request.Amount, balance);

            decimal? cashReceived = null;
            decimal? changeGiven = null;
            if (esEfectivo)
            {
                var recibido = request.CashReceived ?? request.Amount;
                if (recibido < amount)
                    throw new InvalidOperationException("El efectivo recibido no puede ser menor al monto del abono.");

                cashReceived = recibido;
                changeGiven = Math.Max(0m, recibido - amount);
            }

            var payment = new SalePayment
            {
                SaleId = sale.Id,
                PosShiftId = turno?.Id,
                IsInitial = false,
                Amount = amount,
                Method = request.Method,
                CashReceived = cashReceived,
                ChangeGiven = changeGiven,
                PaidAt = paidAt,
                Reference = request.Reference,
                Notes = request.Notes,
                IdempotencyKey = idempotencyKey,
                CreatedAt = nowUtc,
                CreatedBy = request._CreatorId
            };

            context.SalePayments.Add(payment);

            var totalPaid = totalPaidBefore + amount;
            sale.PaymentStatus = totalPaid >= sale.Total
                ? PaymentStatus.Paid
                : totalPaid > 0
                    ? PaymentStatus.Partial
                    : PaymentStatus.Pending;
            sale.UpdatedAt = nowUtc;
            sale.UpdatedBy = request._CreatorId;

            await context.SaveChangesAsync(cancellationToken);

            if (esEfectivo && turno is not null)
            {
                await PosShiftTotals.AddCollectionAsync(context, turno.Id, amount, cancellationToken);
            }

            await tx.CommitAsync(cancellationToken);
            return await GetBySaleId(sale.Id, cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(CancellationToken.None);
            context.ChangeTracker.Clear();

            if (idempotencyKey is not null)
            {
                var yaRegistrado = await context.SalePayments.AsNoTracking().AnyAsync(
                    p => p.SaleId == request.SaleId && p.IdempotencyKey == idempotencyKey,
                    cancellationToken);

                if (yaRegistrado)
                    return await GetBySaleId(request.SaleId, cancellationToken);
            }

            throw new InvalidOperationException(
                "La venta fue modificada por otra operación. Reintente el registro del pago.");
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pgex
            && pgex.ConstraintName == IndiceIdempotencia)
        {
            // Otra petición con la misma clave ganó la carrera: no duplicamos el pago.
            await tx.RollbackAsync(CancellationToken.None);
            context.ChangeTracker.Clear();
            return await GetBySaleId(request.SaleId, cancellationToken);
        }
    }

    private static DateTime ToUtcFromColombia(DateTime value)
    {
        if (value.Kind == DateTimeKind.Utc)
            return value;

        if (value.Kind == DateTimeKind.Local)
            return value.ToUniversalTime();

        // Las fechas/horas sin zona que llegan del POS representan hora de Colombia.
        var unspecified = DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(unspecified, ColombiaTimeZone);
    }
}
