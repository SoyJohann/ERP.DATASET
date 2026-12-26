using ERP.TRAN.CrossLayers.API.Inventario.Audit.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.Audit.Request;
using ERP.TRAN.CrossLayers.API.Inventario.Audit.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.Auditorias.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.Movimientos.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.Movimientos.Request;
using ERP.TRAN.CrossLayers.API.Inventario.UnidadProducto.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.Warehouse.Enums;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.WarehouseInventory;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ERP.Tests.Integration;

public class AuditoriasTests : IntegrationTestBase
{
    [Fact]
    public async Task CrearAuditoria_BloqueaUnidadesYNoPermiteOtraEnProgreso()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);

        var auditoria = await sesion.Auditorias.CreateAudit(CrearAuditoria(), CancellationToken.None);

        Assert.Equal(5, auditoria.TotalExpectedUnits);
        Assert.Equal(0, auditoria.TotalCountedUnits);

        var bloqueadas = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .CountAsync(u => u.BodegaId == Ids.WarehouseId &&
                             u.Status == UnidadProductoStatus.InAuditLock);
        Assert.Equal(5, bloqueadas);

        var detalles = await sesion.Db.UnitProductAudits
            .AsNoTracking()
            .Where(d => d.AuditId == auditoria.Id)
            .ToListAsync();

        Assert.Equal(5, detalles.Count);
        Assert.All(detalles, d => Assert.Equal(UnitProductAuditStatus.NotFound, d.Status));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sesion.Auditorias.CreateAudit(CrearAuditoria(), CancellationToken.None));

        Assert.Contains("Ya hay una auditoría en progreso", ex.Message);
    }

    [Fact]
    public async Task Escaneo_MarcaEncontradaYRechazaDuplicadosYSerialesDesconocidos()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);
        var auditoria = await sesion.Auditorias.CreateAudit(CrearAuditoria(), CancellationToken.None);

        var primero = await sesion.Auditorias.RegisterScanAsync(auditoria.Id, Ids.SerialNumbers[0]);
        Assert.True(primero.IsSuccess, primero.Error.Message);

        var progreso = await sesion.Auditorias.GetAuditProgress(auditoria.Id, CancellationToken.None);
        Assert.Equal(1, progreso.TotalCounted);
        Assert.Equal(1, progreso.TotalFound);
        Assert.Equal(4, progreso.TotalNotFound);

        var duplicado = await sesion.Auditorias.RegisterScanAsync(auditoria.Id, Ids.SerialNumbers[0]);
        Assert.True(duplicado.IsFailure);
        Assert.Contains("ya fue escaneada", duplicado.Error.Message);

        var desconocido = await sesion.Auditorias.RegisterScanAsync(auditoria.Id, "NO-EXISTE-999");
        Assert.True(desconocido.IsFailure);
        Assert.Contains("no corresponde a ningún producto", desconocido.Error.Message);
    }

    [Fact]
    public async Task CerrarAuditoria_ConFaltantes_LosMarcaPerdidaYDescuentaStock()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);
        var auditoria = await sesion.Auditorias.CreateAudit(CrearAuditoria(), CancellationToken.None);

        // Solo se encuentra el primer serial; los otros 4 quedan como faltantes.
        await sesion.Auditorias.RegisterScanAsync(auditoria.Id, Ids.SerialNumbers[0]);

        var cierre = await sesion.Auditorias.CloseAudit(new CloseAuditRequest
        {
            AuditId = auditoria.Id,
            Conclusions = "Faltan 4 equipos en la bodega.",
            _CloserAuth0Id = Ids.AdminId
        }, CancellationToken.None);

        Assert.Equal(4, cierre.TotalMissing);
        Assert.Equal(1, cierre.TotalMatches);
        Assert.Equal(1, cierre.TotalCountedUnits);

        var auditoriaBd = await sesion.Db.Audit.AsNoTracking().SingleAsync(a => a.Id == auditoria.Id);
        Assert.Equal(global::AuditStatus.ClosedWithInconsistences, auditoriaBd.Status);

        var encontrada = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .SingleAsync(u => u.SerialNumber == Ids.SerialNumbers[0]);
        Assert.Equal(UnidadProductoStatus.Available, encontrada.Status);

        var perdidas = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .CountAsync(u => u.BodegaId == Ids.WarehouseId &&
                             u.ProductoVarianteId == Ids.SerialVariantId &&
                             u.Status == UnidadProductoStatus.Lost);
        Assert.Equal(4, perdidas);

        Assert.Equal(1, await StockAsync(sesion, Ids.SerialVariantId)); // 5 - 4 faltantes

        var movimiento = await sesion.Db.Movements
            .AsNoTracking()
            .SingleAsync(m => m.AuditId == auditoria.Id && m.Type == TipoMovimiento.Perdida);
        Assert.Equal(4, movimiento.Quantity);
    }

    [Fact]
    public async Task CerrarAuditoria_ConFaltanteEnEstadoVendido_LoCorrigeAPerdida()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);
        var auditoria = await sesion.Auditorias.CreateAudit(CrearAuditoria(), CancellationToken.None);

        // Solo se encuentra el primer serial; los otros 4 quedan como faltantes.
        await sesion.Auditorias.RegisterScanAsync(auditoria.Id, Ids.SerialNumbers[0]);

        // Simula un faltante que quedó marcado como vendido (por ejemplo, una venta
        // que se coló durante la auditoría). Al cerrar debe quedar como perdido.
        var faltanteVendido = await sesion.Db.UnidadesProductos
            .SingleAsync(u => u.SerialNumber == Ids.SerialNumbers[1]);
        faltanteVendido.Status = UnidadProductoStatus.Sold;
        await sesion.Db.SaveChangesAsync();
        sesion.Db.ChangeTracker.Clear();

        var cierre = await sesion.Auditorias.CloseAudit(new CloseAuditRequest
        {
            AuditId = auditoria.Id,
            Conclusions = "Cierre con faltante marcado previamente como vendido.",
            _CloserAuth0Id = Ids.AdminId
        }, CancellationToken.None);

        Assert.Equal(4, cierre.TotalMissing);

        var perdidas = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .Where(u => u.BodegaId == Ids.WarehouseId &&
                        u.ProductoVarianteId == Ids.SerialVariantId &&
                        u.Status == UnidadProductoStatus.Lost)
            .Select(u => u.SerialNumber)
            .ToListAsync();

        Assert.Equal(4, perdidas.Count);
        Assert.Contains(Ids.SerialNumbers[1], perdidas);
        Assert.DoesNotContain(Ids.SerialNumbers[0], perdidas);
        Assert.False(await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .AnyAsync(u => u.BodegaId == Ids.WarehouseId &&
                           u.ProductoVarianteId == Ids.SerialVariantId &&
                           u.Status == UnidadProductoStatus.Sold));

        var encontrada = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .SingleAsync(u => u.SerialNumber == Ids.SerialNumbers[0]);
        Assert.Equal(UnidadProductoStatus.Available, encontrada.Status);
    }

    [Fact]
    public async Task CrearAuditoria_ExcluyeVendidasYDeOtraBodega()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);
        var segundaBodegaId = await CrearSegundaBodegaAsync(sesion);

        var vendida = await sesion.Db.UnidadesProductos
            .SingleAsync(u => u.SerialNumber == Ids.SerialNumbers[4]);
        vendida.Status = UnidadProductoStatus.Sold;

        sesion.Db.UnidadesProductos.Add(new UnidadProducto
        {
            ProductoVarianteId = Ids.SerialVariantId,
            BodegaId = segundaBodegaId,
            SerialNumber = "OTRA-BODEGA-001",
            Status = UnidadProductoStatus.Available,
            CreatedBy = Ids.AdminId,
            CreatedAt = DateTime.UtcNow
        });
        await sesion.Db.SaveChangesAsync();
        sesion.Db.ChangeTracker.Clear();

        var auditoria = await sesion.Auditorias.CreateAudit(CrearAuditoria(), CancellationToken.None);

        Assert.Equal(4, auditoria.TotalExpectedUnits);

        var detalles = await sesion.Db.UnitProductAudits
            .AsNoTracking()
            .Where(d => d.AuditId == auditoria.Id)
            .ToListAsync();

        Assert.Equal(4, detalles.Count);
        Assert.DoesNotContain(detalles, d => d.Serial == Ids.SerialNumbers[4]);
        Assert.DoesNotContain(detalles, d => d.Serial == "OTRA-BODEGA-001");

        var bloqueadas = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .CountAsync(u => u.BodegaId == Ids.WarehouseId &&
                             u.ProductoVarianteId == Ids.SerialVariantId &&
                             u.Status == UnidadProductoStatus.InAuditLock);
        Assert.Equal(4, bloqueadas);
    }

    [Fact]
    public async Task EscanearUnidadVendidaODeOtraBodega_EsRechazado()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);
        var segundaBodegaId = await CrearSegundaBodegaAsync(sesion);

        var vendida = await sesion.Db.UnidadesProductos
            .SingleAsync(u => u.SerialNumber == Ids.SerialNumbers[4]);
        vendida.Status = UnidadProductoStatus.Sold;

        sesion.Db.UnidadesProductos.Add(new UnidadProducto
        {
            ProductoVarianteId = Ids.SerialVariantId,
            BodegaId = segundaBodegaId,
            SerialNumber = "OTRA-BODEGA-002",
            Status = UnidadProductoStatus.Available,
            CreatedBy = Ids.AdminId,
            CreatedAt = DateTime.UtcNow
        });
        await sesion.Db.SaveChangesAsync();
        sesion.Db.ChangeTracker.Clear();

        var auditoria = await sesion.Auditorias.CreateAudit(CrearAuditoria(), CancellationToken.None);

        var escaneoVendida = await sesion.Auditorias.RegisterScanAsync(auditoria.Id, Ids.SerialNumbers[4]);
        Assert.True(escaneoVendida.IsFailure);
        Assert.Contains("vendida", escaneoVendida.Error.Message, StringComparison.OrdinalIgnoreCase);

        var escaneoOtraBodega = await sesion.Auditorias.RegisterScanAsync(auditoria.Id, "OTRA-BODEGA-002");
        Assert.True(escaneoOtraBodega.IsFailure);
        Assert.Contains("otra bodega", escaneoOtraBodega.Error.Message, StringComparison.OrdinalIgnoreCase);

        var sobrantes = await sesion.Db.UnitProductAudits
            .AsNoTracking()
            .CountAsync(d => d.AuditId == auditoria.Id &&
                             d.Status == UnitProductAuditStatus.ExcessProduct);
        Assert.Equal(0, sobrantes);
    }

    [Fact]
    public async Task RegistrarSobrante_RechazaSerialYaRegistradoYDeOtraBodega()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);
        var auditoria = await sesion.Auditorias.CreateAudit(CrearAuditoria(), CancellationToken.None);
        var segundaBodegaId = await CrearSegundaBodegaAsync(sesion);

        var exYaRegistrado = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sesion.Auditorias.RegisterSurplusUnit(new RegisterSurplusUnitRequest
            {
                AuditId = auditoria.Id,
                Code = Ids.SerialNumbers[0],
                ProductId = Ids.SerialProductBaseId,
                ProductoVariantId = Ids.SerialVariantId,
                PhysicalWarehouseId = Ids.WarehouseId
            }, CancellationToken.None));
        Assert.Contains("ya está registrado", exYaRegistrado.Message, StringComparison.OrdinalIgnoreCase);

        var exOtraBodega = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sesion.Auditorias.RegisterSurplusUnit(new RegisterSurplusUnitRequest
            {
                AuditId = auditoria.Id,
                Code = "NUEVO-OTRA-BODEGA",
                ProductId = Ids.SerialProductBaseId,
                ProductoVariantId = Ids.SerialVariantId,
                PhysicalWarehouseId = segundaBodegaId
            }, CancellationToken.None));
        Assert.Contains("misma bodega", exOtraBodega.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Traspaso_BloqueadoMientrasHayaAuditoriaEnProgreso()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);
        var segundaBodegaId = await CrearSegundaBodegaAsync(sesion);
        await sesion.Auditorias.CreateAudit(CrearAuditoria(), CancellationToken.None);

        // Unidad disponible creada después de iniciar la auditoría (no está bloqueada),
        // pero el traspaso igualmente se rechaza mientras la auditoría siga en progreso.
        var unidadNueva = new UnidadProducto
        {
            ProductoVarianteId = Ids.SerialVariantId,
            BodegaId = Ids.WarehouseId,
            SerialNumber = "NUEVA-POST-AUDITORIA",
            Status = UnidadProductoStatus.Available,
            CreatedBy = Ids.AdminId,
            CreatedAt = DateTime.UtcNow
        };
        sesion.Db.UnidadesProductos.Add(unidadNueva);
        await sesion.Db.SaveChangesAsync();
        sesion.Db.ChangeTracker.Clear();

        var resultado = await sesion.Movimientos.RegistrarMovimientoInventario(new RegistrarMovimientoRequest
        {
            OriginWarehouseId = Ids.WarehouseId,
            DestinationWarehouseId = segundaBodegaId,
            TipoMovimiento = TipoMovimiento.Transferencia,
            ProductIds = [unidadNueva.Id],
            Observations = "Traspaso durante auditoría"
        }, CancellationToken.None);

        Assert.True(resultado.IsFailure);
        Assert.Contains("auditoría", resultado.Error.Message, StringComparison.OrdinalIgnoreCase);

        var unidadBd = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .SingleAsync(u => u.Id == unidadNueva.Id);
        Assert.Equal(Ids.WarehouseId, unidadBd.BodegaId);
        Assert.Equal(UnidadProductoStatus.Available, unidadBd.Status);
    }

    [Fact]
    public async Task CerrarAuditoria_SobranteDeUnidadYaExistente_NoDuplicaUnidadNiStock()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);
        var auditoria = await sesion.Auditorias.CreateAudit(CrearAuditoria(), CancellationToken.None);

        const string serialExtra = "EXTRA-EXISTENTE-001";
        var extra = new UnidadProducto
        {
            ProductoVarianteId = Ids.SerialVariantId,
            BodegaId = Ids.WarehouseId,
            SerialNumber = serialExtra,
            Status = UnidadProductoStatus.Available,
            CreatedBy = Ids.AdminId,
            CreatedAt = DateTime.UtcNow.AddSeconds(10)
        };
        sesion.Db.UnidadesProductos.Add(extra);
        var stock = await sesion.Db.WarehouseStock
            .SingleAsync(s => s.WarehouseId == Ids.WarehouseId &&
                              s.ProductoVarianteId == Ids.SerialVariantId);
        stock.CurrentStock = 6; // 5 originales + la unidad extra ya existente
        await sesion.Db.SaveChangesAsync();
        sesion.Db.ChangeTracker.Clear();

        var escaneo = await sesion.Auditorias.RegisterScanAsync(auditoria.Id, serialExtra);
        Assert.True(escaneo.IsSuccess, escaneo.Error.Message);

        var cierre = await sesion.Auditorias.CloseAudit(new CloseAuditRequest
        {
            AuditId = auditoria.Id,
            Conclusions = "Cierre con sobrante ya existente.",
            _CloserAuth0Id = Ids.AdminId
        }, CancellationToken.None);

        Assert.Equal(1, cierre.TotalSurplus);

        var unidadesExtra = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .CountAsync(u => u.SerialNumber == serialExtra);
        Assert.Equal(1, unidadesExtra);
        Assert.Equal(1, await StockAsync(sesion, Ids.SerialVariantId)); // 6 - 5 faltantes

        var entradaAuditoria = await sesion.Db.Movements
            .AsNoTracking()
            .CountAsync(m => m.AuditId == auditoria.Id && m.Type == TipoMovimiento.Entrada);
        Assert.Equal(0, entradaAuditoria);
    }

    [Fact]
    public async Task CerrarAuditoria_ConSobrante_LoCreaComoUnidadEIngresaStock()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);
        var auditoria = await sesion.Auditorias.CreateAudit(CrearAuditoria(), CancellationToken.None);

        const string serialSobrante = "SOBRANTE-AUDIT-001";

        await sesion.Auditorias.RegisterSurplusUnit(new RegisterSurplusUnitRequest
        {
            AuditId = auditoria.Id,
            Code = serialSobrante,
            ProductId = Ids.SerialProductBaseId,
            ProductoVariantId = Ids.SerialVariantId,
            PhysicalWarehouseId = Ids.WarehouseId,
            Observations = "Encontrado detrás del estante"
        }, CancellationToken.None);

        var cierre = await sesion.Auditorias.CloseAudit(new CloseAuditRequest
        {
            AuditId = auditoria.Id,
            Conclusions = "Se incorpora un equipo sobrante.",
            _CloserAuth0Id = Ids.AdminId
        }, CancellationToken.None);

        Assert.Equal(1, cierre.TotalSurplus);
        Assert.Equal(5, cierre.TotalMissing); // ninguno de los planificados fue escaneado

        var creada = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.SerialNumber == serialSobrante);
        Assert.NotNull(creada);
        Assert.Equal(UnidadProductoStatus.Available, creada.Status);
        Assert.Equal(Ids.WarehouseId, creada.BodegaId);

        // El sobrante suma 1 y los 5 faltantes restan 5: stock final 5 + 1 - 5 = 1.
        Assert.Equal(1, await StockAsync(sesion, Ids.SerialVariantId));

        var movimiento = await sesion.Db.Movements
            .AsNoTracking()
            .SingleAsync(m => m.AuditId == auditoria.Id && m.Type == TipoMovimiento.Entrada);
        Assert.Equal(1, movimiento.Quantity);
    }

    private CreateAuditRequest CrearAuditoria() => new()
    {
        StartDate = DateTime.UtcNow,
        Type = AuditType.General,
        WarehouseId = Ids.WarehouseId,
        ResponsibleId = Ids.AdminId,
        SupervisorId = Ids.AdminId,
        Observations = "Auditoría de prueba",
        IncludeReservedUnits = false,
        _CreatorAuth0Id = Ids.AdminId
    };

    private async Task<int> CrearSegundaBodegaAsync(ErpTestSession sesion)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var warehouse = new Warehouse
        {
            Code = $"WH2-{suffix}",
            Name = $"Bodega Secundaria {suffix}",
            Type = WarehouseType.Principal,
            Status = WarehouseStatus.OnInventory,
            StoreId = Ids.StoreId,
            CreatedBy = Ids.AdminId,
            CreatedAt = DateTime.UtcNow
        };
        sesion.Db.Warehouse.Add(warehouse);
        await sesion.Db.SaveChangesAsync();
        return warehouse.Id;
    }

    private async Task<int> StockAsync(ErpTestSession sesion, int varianteId)
        => await sesion.Db.WarehouseStock
            .AsNoTracking()
            .Where(s => s.WarehouseId == Ids.WarehouseId && s.ProductoVarianteId == varianteId)
            .Select(s => s.CurrentStock)
            .SingleAsync();
}
