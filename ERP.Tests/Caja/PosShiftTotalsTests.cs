using ERP.DATA.Repositories;
using ERP.DATA.Services.CajaService;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Enums;
using ERP.TRAN.CrossLayers.Core.Agreggates.Payments;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Sales;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ERP.Tests.Caja;

public class PosShiftTotalsTests
{
    [Fact]
    public void SplitSale_MapsPaymentMethodsToShiftBuckets()
    {
        Assert.Equal((100m, 0m, 0m, 19m), PosShiftTotals.SplitSale(PaymentMethod.Cash, 100m, 119m));
        Assert.Equal((0m, 100m, 0m, 19m), PosShiftTotals.SplitSale(PaymentMethod.DebitCard, 100m, 119m));
        Assert.Equal((0m, 100m, 0m, 19m), PosShiftTotals.SplitSale(PaymentMethod.CreditCard, 100m, 119m));
        Assert.Equal((0m, 0m, 100m, 19m), PosShiftTotals.SplitSale(PaymentMethod.BankTransfer, 100m, 119m));
        Assert.Equal((0m, 0m, 100m, 19m), PosShiftTotals.SplitSale(PaymentMethod.Nequi, 100m, 119m));
        Assert.Equal((0m, 0m, 0m, 119m), PosShiftTotals.SplitSale(PaymentMethod.Credit, 0m, 119m));
    }

    [Fact]
    public void CalculateRefundAmount_IsProportionalToReturnedQuantity()
    {
        Assert.Equal(50m, PosShiftTotals.CalculateRefundAmount(100m, 2, 1));
        Assert.Equal(119m, PosShiftTotals.CalculateRefundAmount(119m, 1, 1));
        Assert.Equal(33.33m, PosShiftTotals.CalculateRefundAmount(100m, 3, 1));
        Assert.Equal(0m, PosShiftTotals.CalculateRefundAmount(100m, 0, 1));
        Assert.Equal(0m, PosShiftTotals.CalculateRefundAmount(100m, 2, 0));
    }

    [Fact]
    public async Task RecalculateAsync_ComputesNetTotalsFromCompletedSalesAndReturns()
    {
        await using var context = CreateContext();
        var now = DateTime.UtcNow;

        var shift = new PosShift
        {
            PosTerminalId = 1,
            CajeroId = 1,
            InitialCash = 100m,
            OpenedAt = now.AddHours(-2),
            Status = PosShiftStatus.Open
        };
        context.PosShifts.Add(shift);

        var cashSale = NewSale(shift.Id, 119m, PaymentMethod.Cash, 119m, SaleStatus.Completed, now.AddMinutes(-90));
        var cardSale = NewSale(shift.Id, 238m, PaymentMethod.DebitCard, 238m, SaleStatus.Completed, now.AddMinutes(-80));
        var creditSale = NewSale(shift.Id, 500m, PaymentMethod.Credit, 0m, SaleStatus.Completed, now.AddMinutes(-70));
        var cancelledSale = NewSale(shift.Id, 100m, PaymentMethod.Cash, 100m, SaleStatus.Cancelled, now.AddMinutes(-60));

        var cashLine = NewLine(cashSale, 119m);
        var cancelledLine = NewLine(cancelledSale, 100m);
        context.Sales.AddRange(cashSale, cardSale, creditSale, cancelledSale);
        await context.SaveChangesAsync();

        context.SaleReturns.AddRange(
            new SaleReturn
            {
                SaleId = cashSale.Id,
                SaleLineItemId = cashLine.Id,
                ClientId = 1,
                ProductoVarianteId = 1,
                Quantity = 1,
                Motivo = "Devolución total",
                IsFullCancellation = false,
                CreatedAt = now.AddMinutes(-50)
            },
            new SaleReturn
            {
                SaleId = cancelledSale.Id,
                SaleLineItemId = cancelledLine.Id,
                ClientId = 1,
                ProductoVarianteId = 1,
                Quantity = 1,
                Motivo = "Anulación",
                IsFullCancellation = true,
                CreatedAt = now.AddMinutes(-40)
            });
        await context.SaveChangesAsync();

        await PosShiftTotals.RecalculateAsync(context, shift, now);

        Assert.Equal(0m, shift.CashSales);      // 119 vendidos - 119 devueltos
        Assert.Equal(238m, shift.CardSales);
        Assert.Equal(0m, shift.TransferSales);
        Assert.Equal(500m, shift.CreditSales);
        Assert.Equal(100m, shift.TotalExpectedCash); // base 100 + efectivo neto 0
    }

    [Fact]
    public async Task RecalculateAsync_SubtractsReturnFromPreviousShift_WhenProcessedInCurrentShift()
    {
        await using var context = CreateContext();
        var now = DateTime.UtcNow;

        var shift = new PosShift
        {
            PosTerminalId = 1,
            CajeroId = 1,
            InitialCash = 100m,
            OpenedAt = now.AddHours(-1),
            Status = PosShiftStatus.Open
        };
        context.PosShifts.Add(shift);

        var currentSale = NewSale(shift.Id, 200m, PaymentMethod.Cash, 200m, SaleStatus.Completed, now.AddMinutes(-40));
        var previousSale = NewSale(999, 50m, PaymentMethod.Cash, 50m, SaleStatus.Completed, now.AddHours(-3));
        var previousLine = NewLine(previousSale, 50m);

        context.Sales.AddRange(currentSale, previousSale);
        await context.SaveChangesAsync();

        context.SaleReturns.Add(new SaleReturn
        {
            SaleId = previousSale.Id,
            SaleLineItemId = previousLine.Id,
            ClientId = 1,
            ProductoVarianteId = 1,
            Quantity = 1,
            Motivo = "Devolución de turno anterior",
            IsFullCancellation = false,
            CreatedAt = now.AddMinutes(-30)
        });
        await context.SaveChangesAsync();

        await PosShiftTotals.RecalculateAsync(context, shift, now);

        Assert.Equal(150m, shift.CashSales); // 200 del turno actual - 50 devueltos
        Assert.Equal(250m, shift.TotalExpectedCash); // base 100 + efectivo neto 150
    }

    [Fact]
    public async Task RecalculateAsync_DoesNotDoubleSubtractCancelledSaleFromCurrentShift()
    {
        await using var context = CreateContext();
        var now = DateTime.UtcNow;

        var shift = new PosShift
        {
            PosTerminalId = 1,
            CajeroId = 1,
            InitialCash = 100m,
            OpenedAt = now.AddHours(-1),
            Status = PosShiftStatus.Open
        };
        context.PosShifts.Add(shift);

        var cancelledSale = NewSale(shift.Id, 100m, PaymentMethod.Cash, 100m, SaleStatus.Cancelled, now.AddMinutes(-40));
        var line = NewLine(cancelledSale, 100m);

        context.Sales.Add(cancelledSale);
        await context.SaveChangesAsync();

        context.SaleReturns.Add(new SaleReturn
        {
            SaleId = cancelledSale.Id,
            SaleLineItemId = line.Id,
            ClientId = 1,
            ProductoVarianteId = 1,
            Quantity = 1,
            Motivo = "Anulación",
            IsFullCancellation = true,
            CreatedAt = now.AddMinutes(-30)
        });
        await context.SaveChangesAsync();

        await PosShiftTotals.RecalculateAsync(context, shift, now);

        Assert.Equal(0m, shift.CashSales);
        Assert.Equal(100m, shift.TotalExpectedCash);
    }

    [Fact]
    public async Task RecalculateAsync_IncludesReturnsProcessedBetweenShifts()
    {
        await using var context = CreateContext();
        var now = DateTime.UtcNow;

        var previousShift = new PosShift
        {
            PosTerminalId = 1,
            CajeroId = 1,
            InitialCash = 0m,
            OpenedAt = now.AddHours(-3),
            ClosedAt = now.AddHours(-2),
            Status = PosShiftStatus.Closed
        };
        var shift = new PosShift
        {
            PosTerminalId = 1,
            CajeroId = 1,
            InitialCash = 100m,
            OpenedAt = now.AddHours(-1),
            Status = PosShiftStatus.Open
        };
        context.PosShifts.AddRange(previousShift, shift);

        var currentSale = NewSale(shift.Id, 200m, PaymentMethod.Cash, 200m, SaleStatus.Completed, now.AddMinutes(-40));
        var previousSaleBeforeClose = NewSale(previousShift.Id, 50m, PaymentMethod.Cash, 50m, SaleStatus.Completed, now.AddHours(-2.5));
        var previousSaleBetweenShifts = NewSale(previousShift.Id, 30m, PaymentMethod.Cash, 30m, SaleStatus.Completed, now.AddHours(-2.5));
        var lineBeforeClose = NewLine(previousSaleBeforeClose, 50m);
        var lineBetweenShifts = NewLine(previousSaleBetweenShifts, 30m);

        context.Sales.AddRange(currentSale, previousSaleBeforeClose, previousSaleBetweenShifts);
        await context.SaveChangesAsync();

        context.SaleReturns.AddRange(
            new SaleReturn
            {
                SaleId = previousSaleBeforeClose.Id,
                SaleLineItemId = lineBeforeClose.Id,
                ClientId = 1,
                ProductoVarianteId = 1,
                Quantity = 1,
                Motivo = "Devolución ya incluida en el cierre anterior",
                IsFullCancellation = false,
                CreatedAt = now.AddHours(-2.5)
            },
            new SaleReturn
            {
                SaleId = previousSaleBetweenShifts.Id,
                SaleLineItemId = lineBetweenShifts.Id,
                ClientId = 1,
                ProductoVarianteId = 1,
                Quantity = 1,
                Motivo = "Devolución entre turnos",
                IsFullCancellation = false,
                CreatedAt = now.AddMinutes(-90)
            });
        await context.SaveChangesAsync();

        await PosShiftTotals.RecalculateAsync(context, shift, now);

        // Solo se descuenta la devolución posterior al cierre anterior (-2h);
        // la devolución anterior (-2.5h) ya quedó en el cierre del turno previo.
        Assert.Equal(170m, shift.CashSales);
        Assert.Equal(270m, shift.TotalExpectedCash);
    }

    private static MainDataContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<MainDataContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new MainDataContext(options);
    }

    private static Sale NewSale(
        int shiftId,
        decimal total,
        PaymentMethod method,
        decimal paymentAmount,
        SaleStatus status,
        DateTime createdAt)
    {
        return new Sale
        {
            SaleNumber = $"TEST-{Guid.NewGuid():N}",
            ClientId = 1,
            WarehouseId = 1,
            StoreId = 1,
            PosTerminalId = 1,
            PosShiftId = shiftId,
            Status = status,
            Subtotal = total,
            TaxAmount = 0m,
            Total = total,
            CreatedAt = createdAt,
            Payments =
            {
                new SalePayment
                {
                    IsInitial = true,
                    Amount = paymentAmount,
                    Method = method,
                    PaidAt = createdAt,
                    CreatedAt = createdAt
                }
            }
        };
    }

    private static SaleLineItem NewLine(Sale sale, decimal lineTotal)
    {
        var line = new SaleLineItem
        {
            Sale = sale,
            ProductoVarianteId = 1,
            Quantity = 1,
            UnitPrice = lineTotal,
            TaxRate = 0m,
            TaxAmount = 0m,
            LineTotal = lineTotal,
            CreatedAt = sale.CreatedAt
        };
        sale.Lines.Add(line);
        return line;
    }
}
