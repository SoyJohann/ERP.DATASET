using System.ComponentModel;
using System.Globalization;
using ERP.DATA.Repositories;
using ERP.TRAN.CrossLayers.API.AI.Tools.Responses;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ERP.DATA.Services.AIService;

/// <summary>
/// Herramientas de solo lectura que el modelo puede invocar.
/// No escriben en la base: consultan stock y ventas para que el asistente
/// responda con datos reales en lugar de inventarlos.
/// </summary>
public sealed class ErpAiTools
{
    public const string ConsultarStock = "consultar_stock";
    public const string VentasDelDia = "ventas_del_dia";

    private readonly IDbContextFactory<MainDataContext> _contextFactory;
    private readonly AiOptions _options;

    public ErpAiTools(
        IDbContextFactory<MainDataContext> contextFactory,
        IOptions<AiOptions> options)
    {
        _contextFactory = contextFactory;
        _options = options.Value;
    }

    /// <summary>
    /// Declaraciones que se envían al modelo. La descripción y los parámetros
    /// se generan desde los atributos [Description] de los métodos.
    /// </summary>
    public IReadOnlyList<AITool> CrearHerramientas() =>
    [
        AIFunctionFactory.Create(ConsultarStockAsync, new AIFunctionFactoryOptions
        {
            Name = ConsultarStock,
            Description =
                "Consulta el stock actual de una variante por su SKU exacto. " +
                "Devuelve unidades físicas, reservadas y disponibles por bodega. " +
                "Úsala siempre que pregunten por existencias; nunca inventes cantidades."
        }),
        AIFunctionFactory.Create(VentasDelDiaAsync, new AIFunctionFactoryOptions
        {
            Name = VentasDelDia,
            Description =
                "Resume las ventas completadas de un día: cantidad, total vendido, " +
                "ticket promedio, desglose por método de pago y productos más vendidos. " +
                "El total es bruto: no descuenta devoluciones ni ventas anuladas."
        })
    ];

    [Description("Consulta el stock de una variante por su SKU exacto.")]
    public async Task<StockSkuResultado> ConsultarStockAsync(
        [Description("SKU exacto de la variante, por ejemplo POLO-ROJ-M.")] string sku,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            return new StockSkuResultado
            {
                Mensaje = "Debes indicar un SKU para consultar el stock."
            };
        }

        var skuNormalizado = sku.Trim().ToUpperInvariant();

        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var variante = await db.ProductoVariantes
            .AsNoTracking()
            .Where(v => v.SKU.ToUpper() == skuNormalizado && v.IsActive)
            .Select(v => new { v.Id, v.SKU, Producto = v.ProductoBase.Name })
            .FirstOrDefaultAsync(cancellationToken);

        if (variante is null)
        {
            return new StockSkuResultado
            {
                Sku = sku.Trim(),
                Mensaje = $"No existe una variante activa con el SKU '{sku.Trim()}'."
            };
        }

        var bodegas = await (
                from stock in db.WarehouseStock.AsNoTracking()
                join bodega in db.Warehouse.AsNoTracking() on stock.WarehouseId equals bodega.Id
                where stock.ProductoVarianteId == variante.Id
                select new StockBodegaDto
                {
                    Bodega = bodega.Name,
                    Fisico = stock.CurrentStock,
                    Reservado = stock.StockReservado,
                    Minimo = stock.StockMinimo
                })
            .ToListAsync(cancellationToken);

        foreach (var bodega in bodegas)
        {
            bodega.Disponible = bodega.Fisico - bodega.Reservado;
            bodega.BajoMinimo = bodega.Minimo > 0 && bodega.Disponible < bodega.Minimo;
        }

        return new StockSkuResultado
        {
            Encontrado = true,
            Sku = variante.SKU,
            Producto = variante.Producto,
            FisicoTotal = bodegas.Sum(b => b.Fisico),
            ReservadoTotal = bodegas.Sum(b => b.Reservado),
            DisponibleTotal = bodegas.Sum(b => b.Disponible),
            Bodegas = bodegas
        };
    }

    [Description("Resume las ventas completadas de un día.")]
    public async Task<VentasDiaResultado> VentasDelDiaAsync(
        [Description("Fecha en formato yyyy-MM-dd. Si se omite, usa la fecha local de hoy.")] string? fecha = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryObtenerFechaLocal(fecha, out var fechaLocal))
        {
            return new VentasDiaResultado
            {
                Fecha = fecha ?? string.Empty,
                Mensaje = $"No entendí la fecha '{fecha}'. Usa el formato yyyy-MM-dd, por ejemplo 2026-12-14."
            };
        }

        // Las ventas se guardan en UTC, pero el negocio piensa en hora local.
        // El día local se convierte a un rango UTC semiabierto [inicio, fin).
        var offset = TimeSpan.FromHours(_options.ZonaHorariaOffsetHoras);
        var inicioLocal = fechaLocal.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var inicioUtc = DateTime.SpecifyKind(inicioLocal - offset, DateTimeKind.Utc);
        var finUtc = inicioUtc.AddDays(1);

        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var totales = await db.Sales
            .AsNoTracking()
            .Where(s => s.Status == SaleStatus.Completed
                        && s.CreatedAt >= inicioUtc
                        && s.CreatedAt < finUtc)
            .Select(s => s.Total)
            .ToListAsync(cancellationToken);

        var pagos = await (
                from pago in db.SalePayments.AsNoTracking()
                join venta in db.Sales.AsNoTracking() on pago.SaleId equals venta.Id
                where venta.Status == SaleStatus.Completed
                      && venta.CreatedAt >= inicioUtc
                      && venta.CreatedAt < finUtc
                select new { pago.Method, pago.Amount })
            .ToListAsync(cancellationToken);

        var lineas = await (
                from linea in db.SaleLineItems.AsNoTracking()
                join venta in db.Sales.AsNoTracking() on linea.SaleId equals venta.Id
                join variante in db.ProductoVariantes.AsNoTracking() on linea.ProductoVarianteId equals variante.Id
                join producto in db.ProductoBase.AsNoTracking() on variante.ProductoBaseId equals producto.Id
                where venta.Status == SaleStatus.Completed
                      && venta.CreatedAt >= inicioUtc
                      && venta.CreatedAt < finUtc
                select new { variante.SKU, producto.Name, linea.Quantity, linea.LineTotal })
            .ToListAsync(cancellationToken);

        var totalVendido = totales.Sum();

        return new VentasDiaResultado
        {
            Fecha = fechaLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            CantidadVentas = totales.Count,
            TotalVendido = totalVendido,
            TicketPromedio = totales.Count == 0
                ? 0m
                : Math.Round(totalVendido / totales.Count, 2),
            PorMetodoPago = pagos
                .GroupBy(p => p.Method)
                .Select(g => new VentaMetodoPagoDto
                {
                    Metodo = NombreMetodoPago(g.Key),
                    Total = g.Sum(p => p.Amount),
                    CantidadPagos = g.Count()
                })
                .OrderByDescending(p => p.Total)
                .ToList(),
            ProductosMasVendidos = lineas
                .GroupBy(l => new { l.SKU, l.Name })
                .Select(g => new ProductoVendidoDto
                {
                    Sku = g.Key.SKU,
                    Producto = g.Key.Name,
                    Unidades = g.Sum(l => l.Quantity),
                    Total = g.Sum(l => l.LineTotal)
                })
                .OrderByDescending(p => p.Unidades)
                .Take(5)
                .ToList()
        };
    }

    private bool TryObtenerFechaLocal(string? fecha, out DateOnly fechaLocal)
    {
        if (string.IsNullOrWhiteSpace(fecha))
        {
            fechaLocal = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(_options.ZonaHorariaOffsetHoras));
            return true;
        }

        return DateOnly.TryParseExact(
            fecha.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out fechaLocal);
    }

    private static string NombreMetodoPago(PaymentMethod metodo) =>
        metodo switch
        {
            PaymentMethod.Cash => "Efectivo",
            PaymentMethod.CreditCard => "Tarjeta crédito",
            PaymentMethod.DebitCard => "Tarjeta débito",
            PaymentMethod.BankTransfer => "Transferencia",
            PaymentMethod.Nequi => "Nequi",
            PaymentMethod.Credit => "Crédito",
            _ => metodo.ToString()
        };
}
