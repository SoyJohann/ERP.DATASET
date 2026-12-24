using ERP.TRAN.CrossLayers.API.Inventario.Audit.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.Audit.Request;
using ERP.TRAN.CrossLayers.API.Inventario.Audit.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.Auditorias.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.Movimientos.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.UnidadProducto.Enums;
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

    private async Task<int> StockAsync(ErpTestSession sesion, int varianteId)
        => await sesion.Db.WarehouseStock
            .AsNoTracking()
            .Where(s => s.WarehouseId == Ids.WarehouseId && s.ProductoVarianteId == varianteId)
            .Select(s => s.CurrentStock)
            .SingleAsync();
}
