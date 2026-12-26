using ERP.DATA.Repositories;
using ERP.TRAN.CrossLayers.API.Base.ResultPattern;
using ERP.TRAN.CrossLayers.API.Inventario.UnidadProducto.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Requests;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using ERP.TRAN.CrossLayers.Core.Utilities.Base.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MainDataContext = ERP.DATA.Repositories.MainDataContext;

namespace ERP.DATA.Services.VentasService.SaleService;

public partial class SaleService(
    ILogger<SaleService> logger,
    IDbContextFactory<MainDataContext> contextFactory)
{
    private sealed record UnidadSerialVenta(
        int Id,
        string SerialNumber,
        UnidadProductoStatus Status,
        int ProductoVarianteId,
        int BodegaId,
        DateTime CreatedAt);

    /// <summary>
    /// Resultado de validar los seriales explícitos de la venta. Incluye las
    /// unidades disponibles de las variantes serializadas para que la
    /// planificación FIFO no vuelva a consultar la base de datos.
    /// </summary>
    private sealed record ValidacionSerialesVenta(
        Dictionary<int, string> SerialPorLinea,
        List<UnidadSerialVenta> UnidadesDisponibles,
        bool ForzarFifoEstricto);

    /// <summary>
    /// Carga todas las variantes pedidas en una sola consulta.
    /// </summary>
    private static async Task<Result<Dictionary<int, ProductoVariante>>> CargarVariantesVentaAsync(
        MainDataContext db,
        CreateSaleRequest request,
        CancellationToken cancellationToken)
    {
        var ids = request.Lines
            .Select(l => l.ProductoVarianteId)
            .Distinct()
            .ToList();

        var variantes = await db.ProductoVariantes
            .AsNoTracking()
            .Include(v => v.ProductoBase)
            .Where(v => ids.Contains(v.Id))
            .ToListAsync(cancellationToken);

        var porId = variantes.ToDictionary(v => v.Id);
        foreach (var id in ids)
        {
            if (!porId.ContainsKey(id))
                return Result<Dictionary<int, ProductoVariante>>.Failure(
                    new Error("Sale.VariantNotFound", $"La variante con ID #{id} no existe."));
        }

        return Result<Dictionary<int, ProductoVariante>>.Success(porId);
    }

    /// <summary>
    /// Valida primero todos los seriales explícitos de la venta y carga en una
    /// sola consulta las unidades necesarias para el plan FIFO:
    /// - duplicados (sin distinguir mayúsculas),
    /// - existencia y estado de cada serial,
    /// - que el serial pertenezca a la variante serializada y bodega indicadas.
    /// Las unidades disponibles de las variantes serializadas quedan listas
    /// para <see cref="PlanificarSerialesVentaAsync"/> sin repetir validaciones.
    /// </summary>
    private static async Task<Result<ValidacionSerialesVenta>> ValidarSerialesDisponiblesAsync(
        MainDataContext db,
        CreateSaleRequest request,
        Dictionary<int, ProductoVariante> variantesPorId,
        CancellationToken cancellationToken)
    {
        var serialesExplicitos = request.Lines
            .Select(l => l.SerialNumber?.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .ToList();

        if (serialesExplicitos.Count != serialesExplicitos
                .Distinct(StringComparer.OrdinalIgnoreCase).Count())
        {
            return Result<ValidacionSerialesVenta>.Failure(
                new Error("Sale.SerialDuplicated", "Hay seriales repetidos en la venta."));
        }

        var variantesSerializadasIds = request.Lines
            .Where(l => variantesPorId[l.ProductoVarianteId].ProductoBase.RequiereSerial)
            .Select(l => l.ProductoVarianteId)
            .Distinct()
            .ToList();

        // Las líneas por SKU (sin serial explícito) de productos no serializados no
        // entran a la planificación FIFO de seriales, pero igualmente deben verificar
        // que sus unidades físicas no estén bloqueadas por auditoría y que alcance
        // la disponibilidad real (no solo WarehouseStock, que conserva el bloqueo).
        var lineasNoSerializadas = request.Lines
            .Where(l => !variantesPorId[l.ProductoVarianteId].ProductoBase.RequiereSerial)
            .ToList();

        if (lineasNoSerializadas.Count > 0)
        {
            var variantesNoSerializadasIds = lineasNoSerializadas
                .Select(l => l.ProductoVarianteId)
                .Distinct()
                .ToList();

            var resumenUnidadesSku = await db.UnidadesProductos
                .AsNoTracking()
                .Where(u => u.BodegaId == request.WarehouseId &&
                            variantesNoSerializadasIds.Contains(u.ProductoVarianteId))
                .GroupBy(u => u.ProductoVarianteId)
                .Select(g => new
                {
                    ProductoVarianteId = g.Key,
                    Total = g.Count(),
                    Disponibles = g.Count(u => u.Status == UnidadProductoStatus.Available),
                    BloqueadasAuditoria = g.Count(u => u.Status == UnidadProductoStatus.InAuditLock)
                })
                .ToListAsync(cancellationToken);

            foreach (var grupo in lineasNoSerializadas.GroupBy(l => l.ProductoVarianteId))
            {
                var resumen = resumenUnidadesSku
                    .FirstOrDefault(r => r.ProductoVarianteId == grupo.Key);
                // Las variantes legadas sin unidades físicas registradas se validan
                // únicamente contra WarehouseStock en la deducción de inventario.
                if (resumen is null || resumen.Total == 0)
                    continue;

                var solicitado = grupo.Sum(l => l.Quantity);
                if (resumen.Disponibles >= solicitado)
                    continue;

                var nombreProducto = variantesPorId[grupo.Key].ProductoBase.Name;
                if (resumen.Disponibles == 0 && resumen.BloqueadasAuditoria > 0)
                {
                    return Result<ValidacionSerialesVenta>.Failure(
                        new Error("Sale.BlockedByAudit",
                            $"El producto '{nombreProducto}' está bloqueado por una auditoría y no tiene unidades disponibles para vender."));
                }

                return Result<ValidacionSerialesVenta>.Failure(
                    new Error("Sale.InsufficientStock",
                        $"No hay suficientes unidades disponibles para '{nombreProducto}'. " +
                        $"Disponible: {resumen.Disponibles}, solicitado: {solicitado}."));
            }
        }

        if (variantesSerializadasIds.Count == 0 && serialesExplicitos.Count == 0)
        {
            return Result<ValidacionSerialesVenta>.Success(
                new ValidacionSerialesVenta(new(), new(), false));
        }

        var serialesLower = serialesExplicitos
            .Select(s => s.ToLower())
            .Distinct()
            .ToList();

        IQueryable<UnidadProducto> unidadesQuery = db.UnidadesProductos.AsNoTracking();

        if (variantesSerializadasIds.Count > 0 && serialesLower.Count > 0)
        {
            unidadesQuery = unidadesQuery.Where(u =>
                (u.BodegaId == request.WarehouseId &&
                 variantesSerializadasIds.Contains(u.ProductoVarianteId) &&
                 u.Status == UnidadProductoStatus.Available) ||
                serialesLower.Contains(u.SerialNumber.ToLower()));
        }
        else if (variantesSerializadasIds.Count > 0)
        {
            unidadesQuery = unidadesQuery.Where(u =>
                u.BodegaId == request.WarehouseId &&
                variantesSerializadasIds.Contains(u.ProductoVarianteId) &&
                u.Status == UnidadProductoStatus.Available);
        }
        else
        {
            unidadesQuery = unidadesQuery.Where(u =>
                serialesLower.Contains(u.SerialNumber.ToLower()));
        }

        var unidadesRaw = await unidadesQuery
            .Select(u => new
            {
                u.Id,
                u.SerialNumber,
                u.Status,
                u.ProductoVarianteId,
                u.BodegaId,
                u.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var unidades = unidadesRaw
            .Select(u => new UnidadSerialVenta(
                u.Id,
                u.SerialNumber,
                u.Status,
                u.ProductoVarianteId,
                u.BodegaId,
                u.CreatedAt))
            .ToList();

        var serialPorLinea = new Dictionary<int, string>();

        for (var index = 0; index < request.Lines.Count; index++)
        {
            var line = request.Lines[index];
            var raw = line.SerialNumber?.Trim();
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var coincidencias = unidades
                .Where(u => string.Equals(u.SerialNumber, raw, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (coincidencias.Count == 0)
                return Result<ValidacionSerialesVenta>.Failure(
                    new Error("Sale.SerialNotFound", $"El serial {raw} no existe en el inventario."));

            var esSerializada = variantesPorId[line.ProductoVarianteId].ProductoBase.RequiereSerial;

            var unidad = esSerializada
                ? coincidencias.FirstOrDefault(u =>
                      u.ProductoVarianteId == line.ProductoVarianteId &&
                      u.BodegaId == request.WarehouseId &&
                      u.Status == UnidadProductoStatus.Available)
                  ?? coincidencias[0]
                : coincidencias[0];

            var errorEstado = ValidarEstadoSerial(raw, unidad.Status);
            if (errorEstado is not null)
                return Result<ValidacionSerialesVenta>.Failure(errorEstado);

            if (!esSerializada)
                continue;

            if (unidad.ProductoVarianteId != line.ProductoVarianteId ||
                unidad.BodegaId != request.WarehouseId)
            {
                return Result<ValidacionSerialesVenta>.Failure(
                    new Error("Sale.SerialNotAvailable",
                        $"El serial '{raw}' no está disponible en la bodega especificada."));
            }

            serialPorLinea[index] = unidad.SerialNumber;
        }

        var unidadesDisponibles = unidades
            .Where(u =>
                variantesSerializadasIds.Contains(u.ProductoVarianteId) &&
                u.BodegaId == request.WarehouseId &&
                u.Status == UnidadProductoStatus.Available)
            .OrderBy(u => u.CreatedAt)
            .ThenBy(u => u.Id)
            .ToList();

        bool forzarFifoEstricto = false;
        if (variantesSerializadasIds.Count > 0)
        {
            var parametros = await db.Parametros
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
            forzarFifoEstricto = parametros?.ForzarFifoEstricto ?? false;
        }

        return Result<ValidacionSerialesVenta>.Success(
            new ValidacionSerialesVenta(serialPorLinea, unidadesDisponibles, forzarFifoEstricto));
    }

    private static Error? ValidarEstadoSerial(string serial, UnidadProductoStatus status) => status switch
    {
        UnidadProductoStatus.Available => null,
        UnidadProductoStatus.Sold =>
            new Error("Sale.SerialSold", $"El serial {serial} ya fue vendido."),
        UnidadProductoStatus.Separated =>
            new Error("Sale.SerialSeparated", $"El serial {serial} está apartado."),
        UnidadProductoStatus.Blocked or UnidadProductoStatus.InAuditLock =>
            new Error("Sale.SerialBlocked", $"El serial {serial} está bloqueado ({status.GetDisplayName()})."),
        _ =>
            new Error("Sale.SerialNotAvailable", $"El serial {serial} no está disponible (estado: {status.GetDisplayName()}).")
    };
    
    
     /// <summary>
    /// Asigna las unidades físicas de las líneas serializadas usando los datos
    /// ya validados por <see cref="ValidarSerialesDisponiblesAsync"/>.
    /// No vuelve a consultar ni a validar existencia/estado/duplicados de los
    /// seriales explícitos: solo aplica disponibilidad total, FIFO estricto y
    /// completa las unidades automáticas por FIFO.
    /// </summary>
    private static Result<Dictionary<int, List<string>>> PlanificarSerialesVentaAsync(
        CreateSaleRequest request,
        Dictionary<int, ProductoVariante> variantesPorId,
        ValidacionSerialesVenta validacion)
    {
        static Result<Dictionary<int, List<string>>> Fallo(Error error) =>
            Result<Dictionary<int, List<string>>>.Failure(error);

        var asignaciones = new Dictionary<int, List<string>>();

        var lineasSerializadas = request.Lines
            .Select((line, index) => (line, index))
            .Where(x => variantesPorId[x.line.ProductoVarianteId].ProductoBase.RequiereSerial)
            .GroupBy(x => x.line.ProductoVarianteId);

        foreach (var grupo in lineasSerializadas)
        {
            var variante = variantesPorId[grupo.Key];
            var totalSolicitado = grupo.Sum(x => x.line.Quantity);
            if (totalSolicitado <= 0)
                return Fallo(new Error("Sale.InvalidQuantity",
                    $"La cantidad para '{variante.ProductoBase.Name}' debe ser mayor a cero."));

            var disponibles = validacion.UnidadesDisponibles
                .Where(u => u.ProductoVarianteId == variante.Id)
                .ToList();

            if (totalSolicitado > disponibles.Count)
            {
                return Fallo(new Error("Sale.InsufficientStock",
                    $"No hay suficientes unidades serializadas disponibles para '{variante.ProductoBase.Name}'. " +
                    $"Disponible: {disponibles.Count}, solicitado: {totalSolicitado}."));
            }

            var serialesExplicitos = grupo
                .Select(x => validacion.SerialPorLinea.GetValueOrDefault(x.index))
                .Where(s => s is not null)
                .Select(s => s!)
                .ToList();

            // FIFO estricto: si se venden N unidades, el conjunto debe incluir las N
            // más antiguas disponibles (el orden interno de la venta no importa).
            if (validacion.ForzarFifoEstricto)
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
                        return Fallo(new Error("Sale.FifoStrict",
                            $"No se puede despachar el serial '{serial}'. " +
                            $"Por políticas de FIFO estricto de la empresa, debe despachar primero " +
                            $"el serial más antiguo disponible ('{masAntigua.SerialNumber}', ingresado el {masAntigua.CreatedAt:yyyy-MM-dd})."));
                    }

                    return Fallo(new Error("Sale.FifoStrict",
                        $"No se puede despachar el serial '{serial}'. " +
                        $"Por políticas de FIFO estricto de la empresa, al vender {totalSolicitado} unidades " +
                        $"deben despacharse primero las más antiguas disponibles: " +
                        $"{string.Join(", ", ventanaFifo.Select(u => $"'{u.SerialNumber}'"))}."));
                }
            }

            var explicitosSet = serialesExplicitos.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var colaAutomaticos = new Queue<string>(
                disponibles
                    .Select(u => u.SerialNumber)
                    .Where(s => !explicitosSet.Contains(s)));

            foreach (var (line, index) in grupo.OrderBy(x => x.index))
            {
                var asignados = new List<string>(line.Quantity);
                var autoRequeridos = line.Quantity;

                if (validacion.SerialPorLinea.TryGetValue(index, out var serialExplicito))
                {
                    asignados.Add(serialExplicito);
                    autoRequeridos--;
                }

                for (var i = 0; i < autoRequeridos; i++)
                {
                    if (colaAutomaticos.Count == 0)
                    {
                        return Fallo(new Error("Sale.InsufficientStock",
                            $"No hay suficientes unidades serializadas disponibles para '{variante.ProductoBase.Name}'."));
                    }
                    asignados.Add(colaAutomaticos.Dequeue());
                }

                asignaciones[index] = asignados;
            }
        }

        return Result<Dictionary<int, List<string>>>.Success(asignaciones);
    }
}
