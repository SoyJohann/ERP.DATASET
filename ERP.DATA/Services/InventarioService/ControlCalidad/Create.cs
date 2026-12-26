using ERP.TRAN.CrossLayers.API.Base.ResultPattern;
using ERP.TRAN.CrossLayers.API.Inventario.ControlCalidad.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.ControlCalidad.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.Movimientos.Request;
using ERP.TRAN.CrossLayers.API.Pos.Compras.Responses;
using ERP.TRAN.CrossLayers.API.QualityReviews.Responses;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Compras;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Compras.Recepciones;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.QualityReviews;
using ERP.TRAN.CrossLayers.Core.Utilities.Base.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.DATA.Services.InventarioService.ControlCalidad;

public partial class ControlCalidadManager
{
    /// <summary>
    /// Crea el control de calidad para una recepción.
    /// En productos serializados exige la decisión (aprobar/rechazar) por cada serial/IMEI.
    /// </summary>
    public async Task<Result<QualityReviewDetailDto>> Create(
        CreateQualityReviewRequest request,
        CancellationToken cancellationToken = default)
    {
        var oc = await _context.OrdenesDeCompra
            .Include(o => o.Detalles)
                .ThenInclude(d => d.ProductoVariante)
                    .ThenInclude(v => v.ProductoBase)
            .FirstOrDefaultAsync(o => o.Id == request.OrdenCompraId, cancellationToken);

        if (oc == null)
            return Result<QualityReviewDetailDto>.Failure(Error.NotFound("QC.OCNotFound",
                $"La orden de compra #{request.OrdenCompraId} no existe."));

        if (request.Items == null || !request.Items.Any())
            return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.EmptyItems",
                "Debe registrar al menos una línea en el control de calidad."));

        var yaExiste = await _context.QualityReviews
            .AnyAsync(q => q.OrdenCompraId == request.OrdenCompraId, cancellationToken);

        if (yaExiste)
            return Result<QualityReviewDetailDto>.Failure(Error.Failure("QC.AlreadyExists",
                "Ya existe un control de calidad para esta orden de compra."));

        var recepcion = await _context.RecepcionesDeCompra
            .Include(r => r.Detalles)
            .Include(r => r.Unidades)
            .FirstOrDefaultAsync(r => r.Id == request.RecepcionId && r.OrdenCompraId == request.OrdenCompraId, cancellationToken);

        if (recepcion == null)
            return Result<QualityReviewDetailDto>.Failure(Error.NotFound("QC.RecepcionNotFound",
                "No existe una recepción física asociada a esta orden de compra."));

        var recepcionPorDetalle = recepcion.Detalles
            .GroupBy(d => d.DetalleOrdenCompraId)
            .ToDictionary(g => g.Key, g => g.First());

        var itemsPorDetalle = new Dictionary<int, QualityReviewItemRequest>();
        foreach (var item in request.Items)
        {
            if (!itemsPorDetalle.TryAdd(item.DetalleOrdenCompraId, item))
                return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.DuplicateItem",
                    $"La línea de orden #{item.DetalleOrdenCompraId} está repetida en el control de calidad."));

            if (!recepcionPorDetalle.TryGetValue(item.DetalleOrdenCompraId, out var recepcionDetalle))
                return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.ItemNotReceived",
                    $"La línea de orden #{item.DetalleOrdenCompraId} no existe en la recepción."));

            if (item.ProductoVarianteId != recepcionDetalle.ProductoVarianteId)
                return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.VariantMismatch",
                    $"La variante de la línea #{item.DetalleOrdenCompraId} no coincide con la recepción."));

            if (item.CantidadRecibida != recepcionDetalle.CantidadRecibida)
                return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.ReceivedQuantityMismatch",
                    $"La cantidad recibida de la línea #{item.DetalleOrdenCompraId} no coincide con la recepción ({recepcionDetalle.CantidadRecibida:0.##})."));
        }

        var lineasFaltantes = recepcion.Detalles
            .Where(d => d.CantidadRecibida > 0 && !itemsPorDetalle.ContainsKey(d.DetalleOrdenCompraId))
            .ToList();

        if (lineasFaltantes.Count > 0)
            return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.MissingItems",
                $"Faltan líneas recibidas por revisar: {string.Join(", ", lineasFaltantes.Select(d => $"#{d.DetalleOrdenCompraId}"))}."));

        var userId = await userManager.GetUserId();
        var qr = new QualityReview
        {
            OrdenCompraId = request.OrdenCompraId,
            Status = QualityReviewStatus.Pendiente,
            ObservacionesGenerales = request.ObservacionesGenerales,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = userId.Value
        };

        var decisionesUnidad = new List<(UnidadRecepcionCompra Unidad, bool Aprobada, string? Motivo)>();

        foreach (var item in request.Items)
        {
            var recepcionDetalle = recepcionPorDetalle[item.DetalleOrdenCompraId];
            var detalleOc = oc.Detalles.FirstOrDefault(d => d.Id == item.DetalleOrdenCompraId);
            if (detalleOc == null)
                return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.OrderDetailNotFound",
                    $"La línea de orden #{item.DetalleOrdenCompraId} no pertenece a la orden de compra."));

            var productoBase = detalleOc.ProductoVariante.ProductoBase;
            var unidadesRecibidas = recepcion.Unidades
                .Where(u => u.DetalleRecepcionCompraId == recepcionDetalle.Id)
                .ToList();

            decimal cantidadAprobada;
            decimal cantidadRechazada;
            string? motivoRechazo;

            if (productoBase.RequiereSerial)
            {
                if (decimal.Truncate(recepcionDetalle.CantidadRecibida) != recepcionDetalle.CantidadRecibida ||
                    unidadesRecibidas.Count != (int)recepcionDetalle.CantidadRecibida)
                {
                    return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.MissingReceivedUnits",
                        $"La línea '{detalleOc.ProductoVariante.SKU}' está serializada y no tiene seriales recibidos completos para revisar."));
                }

                var decisiones = item.Unidades ?? [];
                if (decisiones.Count != unidadesRecibidas.Count)
                    return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.UnitDecisionsCountMismatch",
                        $"La línea '{detalleOc.ProductoVariante.SKU}' requiere una decisión por cada serial recibido ({unidadesRecibidas.Count})."));

                var unidadPorId = unidadesRecibidas.ToDictionary(u => u.Id);
                var idsDecision = new HashSet<int>();
                var rechazadas = new List<string>();

                foreach (var decision in decisiones)
                {
                    if (!idsDecision.Add(decision.UnidadRecepcionCompraId) ||
                        !unidadPorId.TryGetValue(decision.UnidadRecepcionCompraId, out var unidad))
                    {
                        return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.InvalidUnitDecision",
                            $"La línea '{detalleOc.ProductoVariante.SKU}' contiene una decisión de unidad inválida o repetida."));
                    }

                    if (!decision.Aprobada && string.IsNullOrWhiteSpace(decision.MotivoRechazo))
                        return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.RejectionReasonRequired",
                            $"Debes indicar el motivo de rechazo del serial/IMEI '{unidad.SerialNumber}'."));

                    var motivo = decision.Aprobada ? null : decision.MotivoRechazo!.Trim();
                    decisionesUnidad.Add((unidad, decision.Aprobada, motivo));
                    if (!decision.Aprobada)
                        rechazadas.Add(unidad.SerialNumber);
                }

                cantidadAprobada = decisiones.Count(d => d.Aprobada);
                cantidadRechazada = decisiones.Count(d => !d.Aprobada);
                motivoRechazo = cantidadRechazada > 0
                    ? string.Join("; ", decisiones
                        .Where(d => !d.Aprobada && !string.IsNullOrWhiteSpace(d.MotivoRechazo))
                        .Select(d => d.MotivoRechazo!.Trim())
                        .Distinct())
                    : null;

                if (cantidadRechazada > 0 && string.IsNullOrWhiteSpace(motivoRechazo))
                    motivoRechazo = item.MotivoRechazo ?? "No cumple especificaciones";
            }
            else
            {
                if (item.CantidadAprobada < 0 || item.CantidadRechazada < 0 ||
                    item.CantidadAprobada + item.CantidadRechazada != item.CantidadRecibida)
                {
                    return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.InvalidQuantityDistribution",
                        $"La línea '{detalleOc.ProductoVariante.SKU}' debe distribuir exactamente lo recibido entre aprobado y rechazado."));
                }

                if (decimal.Truncate(item.CantidadAprobada) != item.CantidadAprobada ||
                    decimal.Truncate(item.CantidadRechazada) != item.CantidadRechazada)
                {
                    return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.InvalidQuantity",
                        "Las cantidades aprobadas y rechazadas deben ser enteras."));
                }

                if (item.CantidadRechazada > 0 && string.IsNullOrWhiteSpace(item.MotivoRechazo))
                    return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.RejectionReasonRequired",
                        $"Debes indicar el motivo de rechazo de la línea '{detalleOc.ProductoVariante.SKU}'."));

                cantidadAprobada = item.CantidadAprobada;
                cantidadRechazada = item.CantidadRechazada;
                motivoRechazo = cantidadRechazada > 0 ? item.MotivoRechazo!.Trim() : null;
            }

            qr.Detalles.Add(new QualityReviewDetail
            {
                DetalleOrdenCompraId = item.DetalleOrdenCompraId,
                CantidadRecibida = recepcionDetalle.CantidadRecibida,
                CantidadAprobada = cantidadAprobada,
                CantidadRechazada = cantidadRechazada,
                MotivoRechazo = motivoRechazo
            });
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            _context.QualityReviews.Add(qr);
            await _context.SaveChangesAsync(cancellationToken);

            foreach (var (unidad, aprobada, motivo) in decisionesUnidad)
            {
                unidad.QualityReviewId = qr.Id;
                unidad.Estado = aprobada
                    ? UnidadRecepcionCompraEstado.Aprobada
                    : UnidadRecepcionCompraEstado.Rechazada;
                unidad.MotivoRechazo = motivo;
                qr.UnidadesRecepcionadas.Add(unidad);
            }

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return Result<QualityReviewDetailDto>.Success(MapToDto(qr, recepcion.Id));
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(cancellationToken);
            _logger.LogError(ex, "Error al crear control de calidad para OC #{Id}", request.OrdenCompraId);
            return Result<QualityReviewDetailDto>.Failure(Error.Failure("QC.CreationError",
                "No se pudo registrar el control de calidad."));
        }
    }

    /// <summary>
    /// Aprueba el control de calidad, ingresa únicamente las cantidades/unidades aprobadas y finaliza la OC.
    /// </summary>
    public async Task<Result<QualityReviewDetailDto>> Aprobar(
        AprobarQualityReviewRequest request,
        int aprobadoPor,
        CancellationToken cancellationToken = default)
    {
        var qr = await _context.QualityReviews
            .Include(q => q.Detalles)
                .ThenInclude(d => d.DetalleOrdenCompra)
                    .ThenInclude(d => d.ProductoVariante)
                        .ThenInclude(v => v.ProductoBase)
            .Include(q => q.UnidadesRecepcionadas)
            .FirstOrDefaultAsync(q => q.Id == request.QualityReviewId, cancellationToken);

        if (qr == null)
            return Result<QualityReviewDetailDto>.Failure(Error.NotFound("QC.NotFound",
                "Control de calidad no encontrado."));

        if (qr.Status != QualityReviewStatus.Pendiente)
            return Result<QualityReviewDetailDto>.Failure(Error.Failure("QC.AlreadyProcessed",
                "Este control de calidad ya fue procesado."));

        bool hayRechazados = qr.Detalles.Any(d => d.CantidadRechazada > 0);

        var recepcion = await _context.RecepcionesDeCompra
            .Include(r => r.Detalles)
            .Include(r => r.Unidades)
            .FirstOrDefaultAsync(r => r.OrdenCompraId == qr.OrdenCompraId, cancellationToken);
        if (recepcion == null)
            return Result<QualityReviewDetailDto>.Failure(Error.NotFound("QC.RecepcionNotFound",
                "No existe una recepción física asociada a este control de calidad."));

        var detallesAprobados = qr.Detalles.Where(d => d.CantidadAprobada > 0).ToList();
        if (detallesAprobados.Any(d => decimal.Truncate(d.CantidadAprobada) != d.CantidadAprobada))
            return Result<QualityReviewDetailDto>.Failure(Error.Validation("QC.InvalidQuantity",
                "Las cantidades aprobadas deben ser enteras para poder crear unidades de inventario."));

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            foreach (var detalle in detallesAprobados)
            {
                var detalleOc = detalle.DetalleOrdenCompra;
                var productoBase = detalleOc.ProductoVariante.ProductoBase;
                var detalleRecepcion = recepcion.Detalles
                    .FirstOrDefault(d => d.DetalleOrdenCompraId == detalle.DetalleOrdenCompraId);

                List<string>? seriales = null;
                string? lote = detalleRecepcion?.Lote;
                DateTime? fechaVencimiento = detalleRecepcion?.FechaVencimiento;
                string? ubicacionFisica = detalleRecepcion?.UbicacionFisica;

                if (productoBase.RequiereSerial)
                {
                    var unidadesAprobadas = qr.UnidadesRecepcionadas
                        .Where(u => u.DetalleOrdenCompraId == detalle.DetalleOrdenCompraId &&
                                    u.Estado == UnidadRecepcionCompraEstado.Aprobada)
                        .ToList();

                    if (unidadesAprobadas.Count != (int)detalle.CantidadAprobada)
                        throw new InvalidOperationException(
                            $"La línea '{detalleOc.ProductoVariante.SKU}' tiene {unidadesAprobadas.Count} seriales aprobados y se esperaban {(int)detalle.CantidadAprobada}.");

                    seriales = unidadesAprobadas.Select(u => u.SerialNumber).ToList();
                    lote = unidadesAprobadas.FirstOrDefault()?.Lote ?? lote;
                    fechaVencimiento = unidadesAprobadas.FirstOrDefault()?.FechaVencimiento ?? fechaVencimiento;
                    ubicacionFisica = unidadesAprobadas.FirstOrDefault()?.UbicacionFisica ?? ubicacionFisica;
                }

                await _movimientosManager.RegistrarEnTransaccion(new RegistrarMovimientoEntradaRequest
                {
                    BodegaId = recepcion.BodegaId,
                    ProductoVarianteId = detalleOc.ProductoVarianteId,
                    Cantidad = (int)detalle.CantidadAprobada,
                    CostoUnitario = detalleOc.CostoUnitario,
                    Motivo = $"Ingreso aprobado por calidad — OC #{qr.OrdenCompraId}",
                    ReferenciaId = qr.OrdenCompraId,
                    ReferenciaTipo = "orden_compra",
                    Lote = lote,
                    FechaVencimiento = fechaVencimiento,
                    UbicacionFisica = ubicacionFisica,
                    Seriales = seriales,
                    RequiereSerial = productoBase.RequiereSerial
                }, cancellationToken);

                if (seriales is { Count: > 0 })
                {
                    var serialesLower = seriales.Select(s => s.ToLowerInvariant()).ToList();
                    var unidadesCreadas = await _context.UnidadesProductos
                        .Where(u => u.ProductoVarianteId == detalleOc.ProductoVarianteId &&
                                    u.BodegaId == recepcion.BodegaId &&
                                    serialesLower.Contains(u.SerialNumber.ToLower()))
                        .Select(u => new { u.Id, u.SerialNumber })
                        .ToListAsync(cancellationToken);

                    var idPorSerial = unidadesCreadas.ToDictionary(
                        u => u.SerialNumber,
                        u => u.Id,
                        StringComparer.OrdinalIgnoreCase);

                    foreach (var unidad in qr.UnidadesRecepcionadas.Where(u =>
                                 u.DetalleOrdenCompraId == detalle.DetalleOrdenCompraId &&
                                 u.Estado == UnidadRecepcionCompraEstado.Aprobada))
                    {
                        if (idPorSerial.TryGetValue(unidad.SerialNumber, out var unidadProductoId))
                            unidad.UnidadProductoId = unidadProductoId;
                    }
                }
            }

            qr.Status = hayRechazados ? QualityReviewStatus.AprobadoParcial : QualityReviewStatus.Aprobado;
            qr.ObservacionesGenerales = (qr.ObservacionesGenerales ?? "") +
                $"\nAprobado por {aprobadoPor} el {DateTime.UtcNow:dd/MM/yyyy HH:mm}.";

            // Actualizar estado de la OC → Finalized
            var oc = await _context.OrdenesDeCompra
                .Include(o => o.Observaciones)
                .FirstOrDefaultAsync(o => o.Id == qr.OrdenCompraId, cancellationToken);

            if (oc != null)
            {
                oc.Status = OrdenCompraStatus.Finalized;
                oc.Observaciones.Add(new OrdenCompraObservaciones
                {
                    Texto = hayRechazados
                        ? $"Control de calidad aprobado parcialmente. Mercancía rechazada: {qr.Detalles.Sum(d => d.CantidadRechazada):0.##} unidades."
                        : $"Control de calidad aprobado completamente por {aprobadoPor}.",
                    Fecha = DateTime.UtcNow,
                    EstadoAsociado = OrdenCompraStatus.Finalized,
                    UsuarioId = aprobadoPor
                });
            }

            // Actualizar recepción
            recepcion.Status = hayRechazados
                ? RecepcionCompraStatus.RechazadoParcial
                : RecepcionCompraStatus.Finalizado;

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return Result<QualityReviewDetailDto>.Success(MapToDto(qr, recepcion.Id));
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(cancellationToken);
            _logger.LogError(ex, "Error al ingresar inventario al aprobar control de calidad #{QualityReviewId}", qr.Id);
            return Result<QualityReviewDetailDto>.Failure(Error.Failure("QC.InventoryEntryFailed",
                "No se pudo ingresar el inventario; la aprobación no fue aplicada."));
        }
    }

    /// <summary>
    /// Rechaza el control de calidad completamente.
    /// </summary>
    public async Task<Result<QualityReviewDetailDto>> Rechazar(
        RechazarQualityReviewRequest request,
        int rechazadoPor,
        CancellationToken cancellationToken = default)
    {
        var qr = await _context.QualityReviews
            .Include(q => q.Detalles)
            .Include(q => q.UnidadesRecepcionadas)
            .FirstOrDefaultAsync(q => q.Id == request.QualityReviewId, cancellationToken);

        if (qr == null)
            return Result<QualityReviewDetailDto>.Failure(Error.NotFound("QC.NotFound",
                "Control de calidad no encontrado."));

        if (qr.Status != QualityReviewStatus.Pendiente)
            return Result<QualityReviewDetailDto>.Failure(Error.Failure("QC.AlreadyProcessed",
                "Este control de calidad ya fue procesado."));

        qr.Status = QualityReviewStatus.Rechazado;

        foreach (var detalle in qr.Detalles)
        {
            detalle.CantidadAprobada = 0;
            detalle.CantidadRechazada = detalle.CantidadRecibida;
            detalle.MotivoRechazo = string.IsNullOrWhiteSpace(request.MotivoRechazo)
                ? detalle.MotivoRechazo ?? "Rechazo total"
                : request.MotivoRechazo;
        }

        foreach (var unidad in qr.UnidadesRecepcionadas)
        {
            unidad.Estado = UnidadRecepcionCompraEstado.Rechazada;
            unidad.MotivoRechazo = string.IsNullOrWhiteSpace(request.MotivoRechazo)
                ? "Rechazo total"
                : request.MotivoRechazo;
        }

        var oc = await _context.OrdenesDeCompra
            .Include(o => o.Observaciones)
            .FirstOrDefaultAsync(o => o.Id == qr.OrdenCompraId, cancellationToken);

        if (oc != null)
        {
            oc.Observaciones.Add(new OrdenCompraObservaciones
            {
                Texto = $"Control de calidad RECHAZADO por {rechazadoPor}. Motivo: {request.MotivoRechazo}",
                Fecha = DateTime.UtcNow,
                EstadoAsociado = oc.Status,
                UsuarioId = rechazadoPor
            });
        }

        var recepcion = await _context.RecepcionesDeCompra
            .FirstOrDefaultAsync(r => r.OrdenCompraId == qr.OrdenCompraId, cancellationToken);
        if (recepcion != null)
            recepcion.Status = RecepcionCompraStatus.RechazadoParcial;

        await _context.SaveChangesAsync(cancellationToken);

        return Result<QualityReviewDetailDto>.Success(MapToDto(qr, recepcion?.Id ?? 0));
    }

    /// <summary>
    /// Obtiene el control de calidad por Id de OC.
    /// </summary>
    public async Task<QualityReviewDetailDto?> GetByOrdenCompraId(int ocId, CancellationToken cancellationToken = default)
    {
        var qr = await _context.QualityReviews
            .Include(q => q.Detalles)
                .ThenInclude(d => d.DetalleOrdenCompra)
                    .ThenInclude(d => d.ProductoVariante)
                        .ThenInclude(v => v.ProductoBase)
            .Include(q => q.UnidadesRecepcionadas)
            .AsNoTracking()
            .FirstOrDefaultAsync(q => q.OrdenCompraId == ocId, cancellationToken);

        if (qr == null) return null;

        var recepcionId = await _context.RecepcionesDeCompra
            .Where(r => r.OrdenCompraId == ocId)
            .Select(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return MapToDto(qr, recepcionId);
    }

    private static QualityReviewDetailDto MapToDto(QualityReview qr, int recepcionId) => new(
        qr.Id,
        qr.OrdenCompraId,
        recepcionId,
        qr.Status.ToString(),
        qr.Status switch
        {
            QualityReviewStatus.Pendiente => "Pendiente",
            QualityReviewStatus.Aprobado => "Aprobado",
            QualityReviewStatus.AprobadoParcial => "Aprobado Parcialmente",
            QualityReviewStatus.Rechazado => "Rechazado",
            _ => qr.Status.ToString()
        },
        qr.Detalles?.Sum(d => d.CantidadRecibida) ?? 0,
        qr.Detalles?.Sum(d => d.CantidadAprobada) ?? 0,
        qr.Detalles?.Sum(d => d.CantidadRechazada) ?? 0,
        qr.ObservacionesGenerales,
        qr.Detalles?.Select(d => new QualityReviewItemDto(
            d.Id,
            d.DetalleOrdenCompra?.ProductoVarianteId ?? 0,
            d.DetalleOrdenCompra?.ProductoVariante?.ProductoBase?.Name,
            d.DetalleOrdenCompra?.ProductoVariante?.SKU,
            d.CantidadRecibida,
            d.CantidadAprobada,
            d.CantidadRechazada,
            d.MotivoRechazo,
            d.DetalleOrdenCompraId,
            qr.UnidadesRecepcionadas?
                .Where(u => u.DetalleOrdenCompraId == d.DetalleOrdenCompraId)
                .Select(u => new QualityReviewUnitDto(
                    u.Id,
                    u.SerialNumber,
                    u.Estado.ToString(),
                    u.Estado.GetDisplayName(),
                    u.MotivoRechazo,
                    u.UnidadProductoId
                )).ToList() ?? new()
        )).ToList() ?? new()
    );
}
