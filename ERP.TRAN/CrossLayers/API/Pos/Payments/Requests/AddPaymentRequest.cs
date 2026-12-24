using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;

namespace ERP.TRAN.CrossLayers.API.Pos.Payments.Requests;

public class AddPaymentRequest
{
    public int SaleId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public DateTime? PaidAt { get; set; }

    /// <summary>
    /// Efectivo entregado por el cliente cuando el método es efectivo.
    /// Si no se envía, se asume el monto del abono.
    /// </summary>
    public decimal? CashReceived { get; set; }

    public string? Reference { get; set; }
    public string? Notes { get; set; }

    /// <summary>
    /// Clave opcional para reintentos seguros: la misma clave en la misma venta
    /// no registra el pago dos veces.
    /// </summary>
    public string? IdempotencyKey { get; set; }

    public int _CreatorId { get; set; }

    public bool ParametersAreValid(out string? errors)
    {
        var list = new List<string>();
        if (SaleId <= 0)
            list.Add("La venta es obligatoria.");
        if (Amount <= 0)
            list.Add("El valor del abono debe ser mayor a cero.");
        if (CashReceived.HasValue && CashReceived.Value < 0)
            list.Add("El efectivo recibido no puede ser negativo.");
        if (IdempotencyKey is not null && IdempotencyKey.Trim().Length > 100)
            list.Add("La clave de idempotencia no puede superar 100 caracteres.");

        errors = list.Any() ? string.Join("; ", list) : null;
        return errors == null;
    }
}
