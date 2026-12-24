using System.ComponentModel.DataAnnotations;

namespace ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;

/// <summary>
/// Método con el que se paga una venta.
/// Ojo: <see cref="CreditCard"/> (tarjeta de un banco) no es lo mismo que
/// <see cref="Credit"/> (crédito otorgado por la tienda).
/// </summary>
public enum PaymentMethod
{
    /// <summary>
    /// Dinero en efectivo. Entra al cajón, admite cambio y requiere turno abierto para abonos.
    /// </summary>
    [Display(Name = "Efectivo")]
    Cash = 10,

    /// <summary>
    /// Tarjeta de crédito de un banco. Para la tienda la venta queda PAGADA;
    /// las cuotas e intereses son entre el cliente y el banco.
    /// </summary>
    [Display(Name = "Tarjeta de crédito")]
    CreditCard = 20,

    /// <summary>
    /// Tarjeta débito. La venta queda pagada.
    /// </summary>
    [Display(Name = "Tarjeta débito")]
    DebitCard = 30,

    /// <summary>
    /// Transferencia a la cuenta bancaria del comercio. Requiere referencia en los abonos.
    /// </summary>
    [Display(Name = "Transferencia bancaria")]
    BankTransfer = 40,

    /// <summary>
    /// Pago por Nequi. Se totaliza junto con las transferencias.
    /// </summary>
    [Display(Name = "Nequi")]
    Nequi = 50,

    /// <summary>
    /// Crédito de la TIENDA (fiado): no entra plata en el momento y queda saldo por cobrar.
    /// No usar para tarjetas de crédito. No se acepta como método de un abono.
    /// </summary>
    [Display(Name = "Crédito de la tienda")]
    Credit = 60
}