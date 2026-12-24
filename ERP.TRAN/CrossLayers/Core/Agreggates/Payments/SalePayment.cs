using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Sales;
using ERP.TRAN.CrossLayers.Core.Agreggates.Traceability;
namespace ERP.TRAN.CrossLayers.Core.Agreggates.Payments;

public class SalePayment : EntityWithtraceability
{
    public int SaleId { get; set; }

    /// <summary>
    /// Turno de caja donde se recibió el dinero (pago inicial o abono).
    /// </summary>
    public int? PosShiftId { get; set; }

    /// <summary>
    /// True si es el pago inicial de la venta; false si es un abono posterior.
    /// </summary>
    public bool IsInitial { get; set; }

    public decimal Amount { get; set; }          // Lo que se aplica realmente al pago de la venta
    public PaymentMethod Method { get; set; }
    public decimal? CashReceived { get; set; }    // NUEVO: solo aplica si Method == Cash
    public decimal? ChangeGiven { get; set; }     // NUEVO: CashReceived - Amount, solo si Method == Cash
    public DateTime PaidAt { get; set; } = DateTime.UtcNow;
    public string? Reference { get; set; }
    public string? Notes { get; set; }

    /// <summary>
    /// Clave de idempotencia opcional. Si llega repetida para la misma venta,
    /// el pago no se duplica y se devuelve el estado actual de los pagos.
    /// </summary>
    public string? IdempotencyKey { get; set; }

    public Sale Sale { get; set; } = null!;
    public PosShift? PosShift { get; set; }
}