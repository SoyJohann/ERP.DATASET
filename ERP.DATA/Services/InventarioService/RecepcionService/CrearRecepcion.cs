using ERP.TRAN.CrossLayers.API.Base.ResultPattern;
using ERP.TRAN.CrossLayers.API.Inventario.Recepcion.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Recepcion.Responses;
using ERP.TRAN.CrossLayers.API.Pos.Compras.Responses;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Compras;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Compras.Recepciones;
using ERP.TRAN.CrossLayers.Core.Utilities.Base.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.DATA.Services.InventarioService.RecepcionService;

public partial class RecepcionCompraManager
{
    /// <summary>
    /// Registra la recepción física de una OC (aprobada o enviada).
    /// No afecta stock: las unidades aprobadas ingresan al inventario tras el control de calidad.
    /// Para productos serializados se exige un serial/IMEI por cada unidad recibida.
    /// </summary>
    public async Task<Result<RecepcionDetailDto>> Crear(
        CreateRecepcionRequest request,
        int creadoPor,
        CancellationToken cancellationToken = default)
    {
        var oc = await _context.OrdenesDeCompra
            .Include(o => o.Detalles)
                .ThenInclude(d => d.ProductoVariante)
                    .ThenInclude(v => v.ProductoBase)
            .Include(o => o.Observaciones)
            .FirstOrDefaultAsync(o => o.Id == request.OrdenCompraId, cancellationToken);

        if (oc == null)
            return Result<RecepcionDetailDto>.Failure(Error.NotFound("Recepcion.OCNotFound",
                $"La orden de compra #{request.OrdenCompraId} no existe."));

        if (oc.Status != OrdenCompraStatus.Approved && oc.Status != OrdenCompraStatus.Sent)
            return Result<RecepcionDetailDto>.Failure(Error.Failure("Recepcion.InvalidStatus",
                "Solo se puede recibir mercancía de órdenes Aprobadas o Enviadas al proveedor."));

        var yaRecibida = await _context.RecepcionesDeCompra
            .AnyAsync(r => r.OrdenCompraId == request.OrdenCompraId, cancellationToken);

        if (yaRecibida)
            return Result<RecepcionDetailDto>.Failure(Error.Failure("Recepcion.AlreadyReceived",
                "Esta orden ya tiene una recepción registrada."));

        var bodega = await _context.Warehouse
            .FirstOrDefaultAsync(w => w.Id == request.BodegaId, cancellationToken);

        if (bodega == null)
            return Result<RecepcionDetailDto>.Failure(Error.NotFound("Recepcion.BodegaNotFound",
                $"La bodega #{request.BodegaId} no existe."));

        if (request.Detalles == null || !request.Detalles.Any())
            return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.EmptyDetails",
                "Debe registrar al menos un producto recibido."));

        var user = await userManager.GetUserAuthenticate();
        var detallesOc = oc.Detalles.ToDictionary(d => d.Id);
        var detallesProcesados = new HashSet<int>();
        var preparadas = new List<LineaRecepcionPreparada>();

        foreach (var item in request.Detalles)
        {
            if (!detallesOc.TryGetValue(item.DetalleOrdenCompraId, out var detalleOc))
                return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.DetailNotFound",
                    $"La línea de orden #{item.DetalleOrdenCompraId} no pertenece a esta orden."));

            if (!detallesProcesados.Add(item.DetalleOrdenCompraId))
                return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.DuplicateDetail",
                    $"La línea de orden #{item.DetalleOrdenCompraId} está repetida en la recepción."));

            if (item.ProductoVarianteId != detalleOc.ProductoVarianteId)
                return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.VariantMismatch",
                    $"La variante de la línea #{item.DetalleOrdenCompraId} no coincide con la orden de compra."));

            if (item.CantidadRecibida < 0)
                return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.InvalidQuantity",
                    $"La cantidad recibida de '{detalleOc.ProductoVariante.SKU}' no puede ser negativa."));

            if (item.CantidadRecibida == 0)
                continue;

            if (item.CantidadRecibida > detalleOc.Cantidad)
                return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.QuantityExceedsOrder",
                    $"La cantidad recibida de '{detalleOc.ProductoVariante.SKU}' supera lo pedido ({detalleOc.Cantidad:0.##})."));

            if (decimal.Truncate(item.CantidadRecibida) != item.CantidadRecibida)
                return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.InvalidQuantity",
                    $"La cantidad recibida de '{detalleOc.ProductoVariante.SKU}' debe ser un número entero."));

            var productoBase = detalleOc.ProductoVariante.ProductoBase;
            var seriales = (item.Seriales ?? [])
                .Select(s => s?.Trim() ?? string.Empty)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();

            if (productoBase.RequiereSerial)
            {
                var cantidadEntera = (int)item.CantidadRecibida;
                if (seriales.Count != cantidadEntera)
                    return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.SerialCountMismatch",
                        $"'{detalleOc.ProductoVariante.SKU}' requiere serial/IMEI: se recibieron {cantidadEntera} unidades y se capturaron {seriales.Count} seriales."));

                if (seriales.Distinct(StringComparer.OrdinalIgnoreCase).Count() != seriales.Count)
                    return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.DuplicateSerial",
                        $"Hay seriales/IMEI repetidos en la línea '{detalleOc.ProductoVariante.SKU}'."));
            }
            else if (seriales.Count > 0)
            {
                return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.UnexpectedSerials",
                    $"La variante '{detalleOc.ProductoVariante.SKU}' no maneja seriales; no envíe seriales para esta línea."));
            }

            if (productoBase.EsPerecedero)
            {
                if (string.IsNullOrWhiteSpace(item.Lote) || item.FechaVencimiento == null)
                    return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.LotRequired",
                        $"'{detalleOc.ProductoVariante.SKU}' es perecedero: debes registrar lote y fecha de vencimiento."));
            }

            var detalleRecepcion = new DetalleRecepcionCompra
            {
                DetalleOrdenCompraId = detalleOc.Id,
                ProductoVarianteId = detalleOc.ProductoVarianteId,
                CantidadEsperada = item.CantidadEsperada > 0 ? item.CantidadEsperada : detalleOc.Cantidad,
                CantidadRecibida = item.CantidadRecibida,
                ObservacionItem = Limpiar(item.ObservacionItem),
                Lote = Limpiar(item.Lote),
                FechaVencimiento = item.FechaVencimiento,
                UbicacionFisica = Limpiar(item.UbicacionFisica)
            };

            preparadas.Add(new LineaRecepcionPreparada(detalleOc, detalleRecepcion, seriales));
        }

        if (preparadas.Count == 0)
            return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.EmptyDetails",
                "Debe registrar una cantidad recibida mayor a cero en al menos una línea."));

        var todosLosSeriales = preparadas.SelectMany(p => p.Seriales).ToList();
        if (todosLosSeriales.Distinct(StringComparer.OrdinalIgnoreCase).Count() != todosLosSeriales.Count)
            return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.DuplicateSerial",
                "Hay seriales/IMEI repetidos entre las líneas de la recepción."));

        if (todosLosSeriales.Count > 0)
        {
            var serialesLower = todosLosSeriales.Select(s => s.ToLowerInvariant()).ToList();

            var existeEnInventario = await _context.UnidadesProductos
                .AnyAsync(u => serialesLower.Contains(u.SerialNumber.ToLower()), cancellationToken);

            if (existeEnInventario)
                return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.SerialAlreadyInInventory",
                    "Uno o más seriales/IMEI ya existen en el inventario."));

            var existePendiente = await _context.UnidadesRecepcionCompra
                .AnyAsync(u => serialesLower.Contains(u.SerialNumber.ToLower()), cancellationToken);

            if (existePendiente)
                return Result<RecepcionDetailDto>.Failure(Error.Validation("Recepcion.SerialAlreadyReceived",
                    "Uno o más seriales/IMEI ya fueron registrados en otra recepción."));
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var recepcion = new RecepcionCompra
            {
                OrdenCompraId = request.OrdenCompraId,
                BodegaId = request.BodegaId,
                FechaRecepcion = DateTime.UtcNow,
                Status = RecepcionCompraStatus.EnControlCalidad,
                GuiaRemisionProveedor = Limpiar(request.GuiaRemisionProveedor),
                Observaciones = Limpiar(request.Observaciones),
                CreatedBy = user.Value.Id,
                CreatedAt = DateTime.UtcNow
            };

            foreach (var linea in preparadas)
                recepcion.Detalles.Add(linea.DetalleRecepcion);

            _context.RecepcionesDeCompra.Add(recepcion);
            await _context.SaveChangesAsync(cancellationToken);

            var now = DateTime.UtcNow;
            var unidades = new List<UnidadRecepcionCompra>();
            foreach (var linea in preparadas.Where(l => l.Seriales.Count > 0))
            {
                foreach (var serial in linea.Seriales)
                {
                    unidades.Add(new UnidadRecepcionCompra
                    {
                        RecepcionCompraId = recepcion.Id,
                        DetalleRecepcionCompraId = linea.DetalleRecepcion.Id,
                        DetalleOrdenCompraId = linea.DetalleOc.Id,
                        ProductoVarianteId = linea.DetalleOc.ProductoVarianteId,
                        SerialNumber = serial,
                        Lote = linea.DetalleRecepcion.Lote,
                        FechaVencimiento = linea.DetalleRecepcion.FechaVencimiento,
                        UbicacionFisica = linea.DetalleRecepcion.UbicacionFisica,
                        Estado = UnidadRecepcionCompraEstado.PendienteCalidad,
                        CreatedBy = user.Value.Id,
                        CreatedAt = now
                    });
                }
            }

            if (unidades.Count > 0)
            {
                _context.UnidadesRecepcionCompra.AddRange(unidades);
                await _context.SaveChangesAsync(cancellationToken);
            }

            // 3. Actualizar estado de la OC → Received (pendiente de control de calidad)
            oc.Status = OrdenCompraStatus.Received;
            oc.Observaciones.Add(new OrdenCompraObservaciones
            {
                Texto = $"Mercancía recibida físicamente en bodega '{bodega.Name}'. " +
                        $"Guía: {recepcion.GuiaRemisionProveedor ?? "N/A"}. " +
                        $"Total unidades: {preparadas.Sum(d => d.DetalleRecepcion.CantidadRecibida):0.##}.",
                Fecha = DateTime.UtcNow,
                EstadoAsociado = OrdenCompraStatus.Received,
                UsuarioId = creadoPor
            });

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return Result<RecepcionDetailDto>.Success(MapToDto(recepcion, bodega.Name, preparadas, unidades));
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(cancellationToken);
            _logger.LogError(ex, "Error al registrar recepción de OC #{Id}", request.OrdenCompraId);
            return Result<RecepcionDetailDto>.Failure(Error.Failure("Recepcion.Error", ex.Message));
        }
    }

    private static string? Limpiar(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static RecepcionDetailDto MapToDto(
        RecepcionCompra recepcion,
        string bodegaNombre,
        IEnumerable<LineaRecepcionPreparada> lineas,
        IEnumerable<UnidadRecepcionCompra> unidades)
    {
        var unidadesPorDetalle = unidades
            .GroupBy(u => u.DetalleRecepcionCompraId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return new RecepcionDetailDto(
            recepcion.Id,
            recepcion.OrdenCompraId,
            recepcion.BodegaId,
            bodegaNombre,
            recepcion.Status.ToString(),
            recepcion.Status.GetDisplayName(),
            recepcion.FechaRecepcion,
            recepcion.GuiaRemisionProveedor,
            recepcion.Observaciones,
            lineas.Select(linea =>
            {
                var d = linea.DetalleRecepcion;
                var productoBase = linea.DetalleOc.ProductoVariante.ProductoBase;
                var unidadesDetalle = unidadesPorDetalle.GetValueOrDefault(d.Id) ?? [];
                return new DetalleRecepcionDto(
                    d.Id,
                    d.ProductoVarianteId,
                    productoBase.Name,
                    linea.DetalleOc.ProductoVariante.SKU,
                    d.CantidadEsperada,
                    d.CantidadRecibida,
                    d.ObservacionItem,
                    d.DetalleOrdenCompraId,
                    linea.DetalleOc.ProductoVariante.Atributos,
                    productoBase.RequiereSerial,
                    productoBase.EsPerecedero,
                    d.Lote,
                    d.FechaVencimiento,
                    d.UbicacionFisica,
                    unidadesDetalle.Select(u => new UnidadRecepcionDto(
                        u.Id,
                        u.SerialNumber,
                        u.Lote,
                        u.FechaVencimiento,
                        u.UbicacionFisica,
                        u.Estado.ToString(),
                        u.Estado.GetDisplayName(),
                        u.MotivoRechazo,
                        u.UnidadProductoId
                    )).ToList()
                );
            }).ToList()
        );
    }

    private sealed record LineaRecepcionPreparada(
        DetalleOrdenCompra DetalleOc,
        DetalleRecepcionCompra DetalleRecepcion,
        List<string> Seriales);
}
