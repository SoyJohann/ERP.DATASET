using ERP.DATA.Services.CajaService;
using ERP.TRAN.CrossLayers.API.Base.ResultPattern;
using ERP.TRAN.CrossLayers.API.Inventario.UnidadProducto.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Requests;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Responses;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Enums;
using ERP.TRAN.CrossLayers.Core.Agreggates.Payments;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Sales;
using ERP.TRAN.CrossLayers.Core.Utilities.Base.Enums;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Services.VentasService.SaleService;

public partial class SaleService
{
    /// <summary>
    /// Planifica las unidades físicas de las líneas serializadas de una venta.
    /// - Valida disponibilidad y duplicados.
    /// - Respeta FIFO estricto a nivel de la venta completa (permite vender N
    ///   unidades y despachar las N más antiguas sin importar el orden en que
    ///   el cajero las escanee).
    /// - Si una línea no trae serial, o trae un serial con cantidad mayor a 1,
    ///   completa las unidades restantes con las más antiguas disponibles.
    /// </summary>
    private async Task<Dictionary<int, List<string>>> PlanificarSerialesVentaAsync(
        CreateSaleRequest request,
        Dictionary<int, ProductoVariante> variantesPorId,
        CancellationToken cancellationToken)
    {
        var asignaciones = new Dictionary<int, List<string>>();

        var lineasSerializadas = request.Lines
            .Select((line, index) => (line, index))
            .Where(x => variantesPorId[x.line.ProductoVarianteId].ProductoBase.RequiereSerial)
            .GroupBy(x => x.line.ProductoVarianteId);

        var parametros = await context.Parametros.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        bool forzarFifoEstricto = parametros?.ForzarFifoEstricto ?? false;

        foreach (var grupo in lineasSerializadas)
        {
            var variante = variantesPorId[grupo.Key];
            var totalSolicitado = grupo.Sum(x => x.line.Quantity);
            if (totalSolicitado <= 0)
                throw new InvalidOperationException(
                    $"La cantidad para '{variante.ProductoBase.Name}' debe ser mayor a cero.");

            var disponibles = await context.UnidadesProductos
                .AsNoTracking()
                .Where(u => u.ProductoVarianteId == variante.Id &&
                            u.BodegaId == request.WarehouseId &&
                            u.Status == UnidadProductoStatus.Available)
                .OrderBy(u => u.CreatedAt)
                .ThenBy(u => u.Id)
                .Select(u => new { u.SerialNumber, u.CreatedAt })
                .ToListAsync(cancellationToken);

            if (totalSolicitado > disponibles.Count)
                throw new InvalidOperationException(
                    $"No hay suficientes unidades serializadas disponibles para '{variante.ProductoBase.Name}'. " +
                    $"Disponible: {disponibles.Count}, solicitado: {totalSolicitado}.");

            // Seriales explícitos de todas las líneas de esta variante (se reservan
            // antes de completar las líneas automáticas para no asignarlos dos veces).
            var serialesExplicitos = new List<string>();
            var serialExplicitoPorLinea = new Dictionary<int, string>();
            foreach (var (line, index) in grupo)
            {
                var raw = line.SerialNumber?.Trim();
                if (string.IsNullOrWhiteSpace(raw))
                    continue;

                if (serialesExplicitos.Any(s => string.Equals(s, raw, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException(
                        $"El serial '{raw}' está repetido en la venta.");

                var disponible = disponibles
                    .FirstOrDefault(u => string.Equals(u.SerialNumber, raw, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException(
                        $"El serial '{raw}' no está disponible en la bodega especificada.");

                serialesExplicitos.Add(disponible.SerialNumber);
                serialExplicitoPorLinea[index] = disponible.SerialNumber;
            }

            // FIFO estricto: si se venden N unidades, el conjunto debe incluir las N
            // más antiguas disponibles (el orden interno de la venta no importa).
            if (forzarFifoEstricto)
            {
                var ventanaFifo = disponibles.Take(totalSolicitado).ToList();
                var permitidos = ventanaFifo
                    .Select(u => u.SerialNumber)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var serial in serialesExplicitos)
                {
                    if (permitidos.Contains(serial))
                        continue;

                    if (totalSolicitado == 1)
                    {
                        var masAntigua = ventanaFifo[0];
                        throw new InvalidOperationException(
                            $"No se puede despachar el serial '{serial}'. " +
                            $"Por políticas de FIFO estricto de la empresa, debe despachar primero " +
                            $"el serial más antiguo disponible ('{masAntigua.SerialNumber}', ingresado el {masAntigua.CreatedAt:yyyy-MM-dd}).");
                    }

                    throw new InvalidOperationException(
                        $"No se puede despachar el serial '{serial}'. " +
                        $"Por políticas de FIFO estricto de la empresa, al vender {totalSolicitado} unidades " +
                        $"deben despacharse primero las más antiguas disponibles: " +
                        $"{string.Join(", ", ventanaFifo.Select(u => $"'{u.SerialNumber}'"))}.");
                }
            }

            var colaAutomaticos = new Queue<string>(
                disponibles
                    .Select(u => u.SerialNumber)
                    .Where(s => !serialesExplicitos.Contains(s, StringComparer.OrdinalIgnoreCase)));

            foreach (var (line, index) in grupo.OrderBy(x => x.index))
            {
                var asignados = new List<string>();
                var autoRequeridos = line.Quantity;

                if (serialExplicitoPorLinea.TryGetValue(index, out var serialExplicito))
                {
                    asignados.Add(serialExplicito);
                    autoRequeridos--;
                }

                for (var i = 0; i < autoRequeridos; i++)
                {
                    if (colaAutomaticos.Count == 0)
                        throw new InvalidOperationException(
                            $"No hay suficientes unidades serializadas disponibles para '{variante.ProductoBase.Name}'.");
                    asignados.Add(colaAutomaticos.Dequeue());
                }

                asignaciones[index] = asignados;
            }
        }

        return asignaciones;
    }

    public async Task<Result<SaleDetailDto>> CreateAsync(CreateSaleRequest request, CancellationToken cancellationToken = default)
    {
        // FIX: "errors ?? ..." evita el warning CS8604 (errors puede ser null según el compilador)
        if (!request.ParametersAreValid(out var errors))
            return Result<SaleDetailDto>.Failure(new Error("Sale.InvalidParameters", errors ?? "Parámetros inválidos."));

        var client = await context.Clients.FindAsync([request.ClientId], cancellationToken);
        if (client == null)
            return Result<SaleDetailDto>.Failure(new Error("Sale.ClientNotFound", "Cliente no encontrado."));

        var warehouse = await context.Warehouse.FindAsync([request.WarehouseId], cancellationToken);
        if (warehouse == null)
            return Result<SaleDetailDto>.Failure(new Error("Sale.WarehouseNotFound", "Bodega no encontrada."));

        var store = await context.Store.FindAsync([request.StoreId], cancellationToken);
        if (store == null)
            return Result<SaleDetailDto>.Failure(new Error("Sale.StoreNotFound", "Tienda no encontrada."));

        // NUEVO (#15): la bodega debe pertenecer a la tienda de la venta.
        // Sin esto se podía descontar stock de una bodega de otra tienda.
        if (warehouse.StoreId != request.StoreId)
            return Result<SaleDetailDto>.Failure(new Error("Sale.WarehouseStoreMismatch",
                "La bodega seleccionada no pertenece a la tienda indicada."));

        // NUEVO (caja): si la venta viene de un turno de caja, debe quedar amarrada
        // a ese turno/terminal y validarse contra el usuario, la tienda y la bodega.
        PosShift? shift = null;
        if (request.PosShiftId.HasValue)
        {
            shift = await context.PosShifts
                .Include(s => s.PosTerminal)
                .FirstOrDefaultAsync(s => s.Id == request.PosShiftId.Value, cancellationToken);

            if (shift is null)
                return Result<SaleDetailDto>.Failure(new Error("Sale.ShiftNotFound",
                    "El turno de caja no existe."));

            if (shift.Status != PosShiftStatus.Open)
                return Result<SaleDetailDto>.Failure(new Error("Sale.ShiftClosed",
                    "El turno de caja ya está cerrado. Abra una caja nueva para vender."));

            if (shift.CajeroId != request._CreatorAuth0Id)
                return Result<SaleDetailDto>.Failure(new Error("Sale.ShiftNotOwned",
                    "El turno de caja no pertenece al usuario autenticado."));

            if (shift.PosTerminal is null)
                return Result<SaleDetailDto>.Failure(new Error("Sale.ShiftTerminalMissing",
                    "El turno de caja no tiene una terminal asociada."));

            if (request.PosTerminalId.HasValue && request.PosTerminalId.Value != shift.PosTerminalId)
                return Result<SaleDetailDto>.Failure(new Error("Sale.ShiftTerminalMismatch",
                    "La terminal de caja no corresponde al turno indicado."));

            if (shift.PosTerminal.StoreId != request.StoreId)
                return Result<SaleDetailDto>.Failure(new Error("Sale.ShiftStoreMismatch",
                    "La tienda de la venta no corresponde a la tienda del turno de caja."));

            if (shift.PosTerminal.WarehouseId != request.WarehouseId)
                return Result<SaleDetailDto>.Failure(new Error("Sale.ShiftWarehouseMismatch",
                    "La bodega de la venta no corresponde a la bodega del turno de caja."));

            // Si el cliente HTTP no envió la terminal, se toma la del turno.
            request.PosTerminalId = shift.PosTerminalId;
        }

        return await Result<SaleDetailDto>.TryAsync(async () =>
        {
            await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);

            var sale = new Sale
            {
                // Clave provisional única para obtener el Id de la venta sin choques
                // entre ventas concurrentes; luego se reemplaza por el número definitivo.
                SaleNumber = $"PROV-{Guid.NewGuid():N}",
                ClientId = request.ClientId,
                WarehouseId = request.WarehouseId,
                StoreId = request.StoreId,
                PosTerminalId = shift?.PosTerminalId ?? request.PosTerminalId,
                PosShiftId = shift?.Id,
                Status = SaleStatus.Completed,
                Notes = request.Notes,
                CreatedBy = request._CreatorAuth0Id,
                CreatedAt = DateTime.UtcNow,
                FactusStatus = "Pendiente"
            };

            context.Sales.Add(sale);
            await context.SaveChangesAsync(cancellationToken);

            sale.SaleNumber = $"POS-{DateTime.UtcNow:yyyyMMdd}-{sale.Id:D4}";

            decimal subtotal = 0;
            decimal totalTax = 0;

            // Lista temporal para almacenar referencias antes de construir el DTO final
            var pendingLineItems = new List<(SaleLineItem Item, string ProductName, string Sku, string? SerialNumber)>();

            // 1. Obtener todas las variantes y planificar las unidades serializadas
            // (FIFO automático para las líneas sin serial o con cantidad > 1).
            var variantesPorId = new Dictionary<int, ProductoVariante>();
            foreach (var line in request.Lines)
            {
                if (variantesPorId.ContainsKey(line.ProductoVarianteId))
                    continue;

                var variante = await context.ProductoVariantes
                    .AsNoTracking()
                    .Include(v => v.ProductoBase)
                    .FirstOrDefaultAsync(v => v.Id == line.ProductoVarianteId, cancellationToken)
                    ?? throw new InvalidOperationException($"La variante con ID #{line.ProductoVarianteId} no existe.");
                variantesPorId[line.ProductoVarianteId] = variante;
            }

            var serialesPlanificados = await PlanificarSerialesVentaAsync(request, variantesPorId, cancellationToken);

            for (var lineIndex = 0; lineIndex < request.Lines.Count; lineIndex++)
            {
                var line = request.Lines[lineIndex];
                var variante = variantesPorId[line.ProductoVarianteId];

                if (line.Quantity <= 0)
                    throw new InvalidOperationException($"La cantidad para '{variante.ProductoBase.Name}' debe ser mayor a cero.");

                // Fallback de Precio y Tarifa de IVA (Variante -> ProductoBase)
                var unitPrice = line.UnitPrice ?? (variante.PrecioVenta > 0 ? variante.PrecioVenta : variante.ProductoBase.PrecioVenta);
                var taxRate = line.TaxRate ?? (variante.ProductoBase.ExentoIVA ? 0m : variante.ProductoBase.PorcentajeIVA);

                if (variante.ProductoBase.RequiereSerial)
                {
                    // Cada unidad física serializada es una línea de venta independiente
                    // (Quantity = 1) con su propio UnidadProductoId y serial real.
                    foreach (var serialAsignado in serialesPlanificados[lineIndex])
                    {
                        var (movementId, unidadProductoId, costoVentaTotal) = await StockHelper.DeductInventoryAsync(
                            context,
                            request.WarehouseId,
                            variante.ProductoBaseId,
                            line.ProductoVarianteId,
                            1,
                            $"Venta {sale.SaleNumber}",
                            request._CreatorAuth0Id,
                            sale.Id,
                            serialAsignado,
                            cancellationToken);

                        var unitSubtotal = unitPrice ?? 0m;
                        var unitTax = Math.Round(unitSubtotal * taxRate, 2);
                        var unitTotal = unitSubtotal + unitTax;

                        var saleLine = new SaleLineItem
                        {
                            SaleId = sale.Id,
                            ProductoVarianteId = line.ProductoVarianteId,
                            UnidadProductoId = unidadProductoId,
                            Quantity = 1,
                            UnitPrice = unitSubtotal,
                            TaxRate = taxRate,
                            TaxAmount = unitTax,
                            LineTotal = unitTotal,
                            MovementId = movementId,
                            CostoVentaTotal = costoVentaTotal,
                            CreatedBy = request._CreatorAuth0Id,
                            CreatedAt = DateTime.UtcNow
                        };

                        context.SaleLineItems.Add(saleLine);
                        subtotal += unitSubtotal;
                        totalTax += unitTax;

                        pendingLineItems.Add((saleLine, variante.ProductoBase.Name, variante.SKU, serialAsignado));
                    }

                    continue;
                }

                // Productos no serializados: se conserva el consumo FIFO por capas.
                var qty = line.Quantity;
                var lineSubtotal = unitPrice * qty;
                var lineTax = Math.Round((lineSubtotal ?? 0) * taxRate, 2);
                var lineTotal = lineSubtotal + lineTax;

                var (movementIdNoSerial, unidadProductoIdNoSerial, costoVentaTotalNoSerial) = await StockHelper.DeductInventoryAsync(
                    context,
                    request.WarehouseId,
                    variante.ProductoBaseId,
                    line.ProductoVarianteId,
                    qty,
                    $"Venta {sale.SaleNumber}",
                    request._CreatorAuth0Id,
                    sale.Id,
                    null,
                    cancellationToken);

                var saleLineNoSerial = new SaleLineItem
                {
                    SaleId = sale.Id,
                    ProductoVarianteId = line.ProductoVarianteId,
                    UnidadProductoId = unidadProductoIdNoSerial,
                    Quantity = qty,
                    UnitPrice = unitPrice ?? 0,
                    TaxRate = taxRate,
                    TaxAmount = lineTax,
                    LineTotal = lineTotal ?? 0,
                    MovementId = movementIdNoSerial,
                    CostoVentaTotal = costoVentaTotalNoSerial,
                    CreatedBy = request._CreatorAuth0Id,
                    CreatedAt = DateTime.UtcNow
                };

                context.SaleLineItems.Add(saleLineNoSerial);
                subtotal += lineSubtotal ?? 0;
                totalTax += lineTax;

                pendingLineItems.Add((saleLineNoSerial, variante.ProductoBase.Name, variante.SKU, null));
            }

            sale.Subtotal = subtotal;
            sale.TaxAmount = totalTax;
            sale.Total = subtotal + totalTax;

            SalePayment? payment = null;
            decimal appliedAmount = 0m;
            decimal? cashReceived = null;
            decimal? changeGiven = null;

            if (request.PaymentMethod == PaymentMethod.Credit)
            {
                if (request.PaymentAmount > 0m)
                    throw new InvalidOperationException(
                        "Una venta a crédito no registra pago inicial. Use el método de pago real para registrar el abono.");
            }
            else
            {
                if (request.PaymentMethod is PaymentMethod.DebitCard or PaymentMethod.CreditCard
                        or PaymentMethod.BankTransfer or PaymentMethod.Nequi
                    && request.PaymentAmount > sale.Total)
                {
                    throw new InvalidOperationException(
                        "El pago con tarjeta o transferencia no puede exceder el total de la venta.");
                }

                appliedAmount = Math.Min(request.PaymentAmount, sale.Total);

                if (appliedAmount > 0m)
                {
                    if (request.PaymentMethod == PaymentMethod.Cash && request.CashReceived.HasValue)
                    {
                        cashReceived = request.CashReceived.Value;
                        changeGiven = Math.Max(0m, cashReceived.Value - appliedAmount);
                    }

                    payment = new SalePayment
                    {
                        Sale = sale,
                        PosShiftId = shift?.Id,
                        IsInitial = true,
                        Amount = appliedAmount,
                        Method = request.PaymentMethod,
                        CashReceived = cashReceived,
                        ChangeGiven = changeGiven,
                        PaidAt = DateTime.UtcNow,
                        CreatedBy = request._CreatorAuth0Id,
                        CreatedAt = DateTime.UtcNow
                    };
                    context.SalePayments.Add(payment);
                }
            }

            sale.PaymentStatus = appliedAmount >= sale.Total
                ? PaymentStatus.Paid
                : appliedAmount > 0
                    ? PaymentStatus.Partial
                    : PaymentStatus.Pending;

            // Guardar cambios finales para generar las PKs de SaleLineItems y SalePayment
            await context.SaveChangesAsync(cancellationToken);

            // Actualizar el turno de caja en la misma transacción. Si el turno
            // se cerró mientras se confirmaba la venta, esto lanza y revierte todo.
            if (shift is not null)
            {
                await PosShiftTotals.AddSaleAsync(
                    context,
                    shift.Id,
                    payment?.Method ?? request.PaymentMethod,
                    appliedAmount,
                    sale.Total,
                    cancellationToken);
            }

            await tx.CommitAsync(cancellationToken);

            // Mapear los DTOs de salida con los IDs persistidos
            var lineDetails = pendingLineItems.Select(x => new SaleLineDetailDto(
                x.Item.Id,
                x.Item.ProductoVarianteId,
                x.ProductName,
                x.Sku,
                x.SerialNumber,
                x.Item.Quantity,
                x.Item.UnitPrice,
                x.Item.TaxRate,
                x.Item.TaxAmount,
                x.Item.LineTotal,
                x.Item.MovementId
            )).ToList();

            return new SaleDetailDto(
                sale.Id,
                sale.SaleNumber,
                sale.CreatedAt,
                client.Name,
                client.IdentificationNumber,
                client.Email,
                client.PhoneNumber,
                client.Address,
                warehouse.Name,
                sale.Subtotal,
                sale.TaxAmount,
                sale.Total,
                sale.Status.GetDisplayName(),
                sale.PaymentStatus,
                sale.Notes,
                sale.FactusInvoiceNumber,
                sale.FactusStatus,
                sale.FactusCufe,
                sale.FactusQrUrl,
                lineDetails);
        },
        ex => ex is DbUpdateConcurrencyException
            ? new Error("Sale.ConcurrencyConflict", "Conflicto de concurrencia al descontar inventario. Reintente la venta.")
            : new Error("Sale.UnexpectedError", ex.Message));
    }
}