using ERP.TRAN.CrossLayers.API.Inventario.ControlCalidad.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.OrdenDeCompra.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Recepcion.Requests;
using ERP.TRAN.CrossLayers.API.Pos.Compras.Responses;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ERP.Tests.Integration;

public class ComprasProveedoresTests : IntegrationTestBase
{
    [Fact]
    public async Task Proveedor_SeCreaConAuditoriaDeUsuario()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);

        var proveedor = await sesion.Proveedores.AddProveedorAsync(new Proveedor
        {
            Name = "Distribuidora Nueva",
            Nit = "777000111",
            Address = "Calle 10",
            Phone = "3000000000",
            IsActive = true
        }, CancellationToken.None);

        var guardado = await sesion.Db.Supplier.AsNoTracking().SingleAsync(p => p.Id == proveedor.Id);

        Assert.Equal("Distribuidora Nueva", guardado.Name);
        Assert.Equal(Ids.AdminId, guardado.CreatedBy);
        Assert.True(guardado.IsActive);
    }

    [Fact]
    public async Task FlujoCompleto_Compra_IngresaStockSoloAlAprobarCalidad()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);
        var stockAntes = await StockAsync(sesion, Ids.SerialVariantId);

        var oc = await sesion.Ordenes.Create(new CreateOrdenCompraRequest
        {
            ProveedorId = Ids.SupplierId,
            Observaciones = ["Compra de prueba"],
            Detalles =
            [
                new CreateDetalleOrdenCompraRequest
                {
                    ProductoVarianteId = Ids.SerialVariantId,
                    Cantidad = 3,
                    CostoUnitario = 28_000m
                }
            ]
        }, CancellationToken.None);

        Assert.True(oc.IsSuccess, oc.Error.Message);

        var aprobada = await sesion.Ordenes.Aprobar(oc.Value.Id, Ids.AdminId, "Aprobada en prueba", CancellationToken.None);
        Assert.True(aprobada.IsSuccess, aprobada.Error.Message);
        Assert.Equal(OrdenCompraStatus.Approved.ToString(), aprobada.Value.Status);

        var detalleOcId = aprobada.Value.Detalles.Single().Id;

        var recepcion = await sesion.Recepciones.Crear(new CreateRecepcionRequest
        {
            OrdenCompraId = oc.Value.Id,
            BodegaId = Ids.WarehouseId,
            GuiaRemisionProveedor = "GUIA-001",
            Detalles =
            [
                new DetalleRecepcionRequest
                {
                    DetalleOrdenCompraId = detalleOcId,
                    ProductoVarianteId = Ids.SerialVariantId,
                    CantidadEsperada = 3,
                    CantidadRecibida = 3
                }
            ]
        }, Ids.AdminId, CancellationToken.None);

        Assert.True(recepcion.IsSuccess, recepcion.Error.Message);

        // La recepción física NO debe mover el stock; solo el control de calidad.
        Assert.Equal(stockAntes, await StockAsync(sesion, Ids.SerialVariantId));

        var calidad = await sesion.Calidad.Create(new CreateQualityReviewRequest
        {
            OrdenCompraId = oc.Value.Id,
            RecepcionId = recepcion.Value.Id,
            ObservacionesGenerales = "Todo conforme",
            Items =
            [
                new QualityReviewItemRequest
                {
                    DetalleOrdenCompraId = detalleOcId,
                    ProductoVarianteId = Ids.SerialVariantId,
                    CantidadRecibida = 3,
                    CantidadAprobada = 3,
                    CantidadRechazada = 0
                }
            ]
        }, CancellationToken.None);

        Assert.True(calidad.IsSuccess, calidad.Error.Message);

        var aprobacion = await sesion.Calidad.Aprobar(new AprobarQualityReviewRequest
        {
            QualityReviewId = calidad.Value.Id,
            BodegaId = Ids.WarehouseId
        }, Ids.AdminId, CancellationToken.None);

        Assert.True(aprobacion.IsSuccess, aprobacion.Error.Message);

        Assert.Equal(stockAntes + 3, await StockAsync(sesion, Ids.SerialVariantId));

        var ocFinal = await sesion.Db.OrdenesDeCompra
            .AsNoTracking()
            .SingleAsync(o => o.Id == oc.Value.Id);
        Assert.Equal(OrdenCompraStatus.Finalized, ocFinal.Status);

        var unidades = await sesion.Db.UnidadesProductos
            .AsNoTracking()
            .CountAsync(u => u.ProductoVarianteId == Ids.SerialVariantId);
        Assert.Equal(8, unidades); // 5 sembradas + 3 aprobadas
    }

    [Fact]
    public async Task Recepcion_DeOrdenPendienteDeAprobacion_EsRechazada()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);

        var oc = await sesion.Ordenes.Create(new CreateOrdenCompraRequest
        {
            ProveedorId = Ids.SupplierId,
            Detalles =
            [
                new CreateDetalleOrdenCompraRequest
                {
                    ProductoVarianteId = Ids.SimpleVariantId,
                    Cantidad = 1,
                    CostoUnitario = 10_000m
                }
            ]
        }, CancellationToken.None);

        var recepcion = await sesion.Recepciones.Crear(new CreateRecepcionRequest
        {
            OrdenCompraId = oc.Value.Id,
            BodegaId = Ids.WarehouseId,
            Detalles =
            [
                new DetalleRecepcionRequest
                {
                    DetalleOrdenCompraId = oc.Value.Detalles.Single().Id,
                    ProductoVarianteId = Ids.SimpleVariantId,
                    CantidadEsperada = 1,
                    CantidadRecibida = 1
                }
            ]
        }, Ids.AdminId, CancellationToken.None);

        Assert.True(recepcion.IsFailure);
        Assert.Contains("Aprobadas o Enviadas", recepcion.Error.Message);
    }

    [Fact]
    public async Task Recepcion_Duplicada_EsRechazada()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);

        var oc = await sesion.Ordenes.Create(new CreateOrdenCompraRequest
        {
            ProveedorId = Ids.SupplierId,
            Detalles =
            [
                new CreateDetalleOrdenCompraRequest
                {
                    ProductoVarianteId = Ids.SimpleVariantId,
                    Cantidad = 2,
                    CostoUnitario = 10_000m
                }
            ]
        }, CancellationToken.None);

        await sesion.Ordenes.Aprobar(oc.Value.Id, Ids.AdminId, null, CancellationToken.None);

        var detalleId = (await sesion.Db.OrdenesDeCompra
            .Include(o => o.Detalles)
            .AsNoTracking()
            .SingleAsync(o => o.Id == oc.Value.Id))
            .Detalles.Single().Id;

        CreateRecepcionRequest NuevaRecepcion() => new()
        {
            OrdenCompraId = oc.Value.Id,
            BodegaId = Ids.WarehouseId,
            Detalles =
            [
                new DetalleRecepcionRequest
                {
                    DetalleOrdenCompraId = detalleId,
                    ProductoVarianteId = Ids.SimpleVariantId,
                    CantidadEsperada = 2,
                    CantidadRecibida = 2
                }
            ]
        };

        var primera = await sesion.Recepciones.Crear(NuevaRecepcion(), Ids.AdminId, CancellationToken.None);
        Assert.True(primera.IsSuccess, primera.Error.Message);

        var segunda = await sesion.Recepciones.Crear(NuevaRecepcion(), Ids.AdminId, CancellationToken.None);
        Assert.True(segunda.IsFailure);
        // La primera recepción deja la OC en estado "Received"; una segunda recepción
        // ya no es válida (el mensaje puede venir por estado o por duplicidad).
        Assert.True(
            segunda.Error.Message.Contains("Solo se puede recibir") ||
            segunda.Error.Message.Contains("ya tiene una recepción"),
            segunda.Error.Message);
    }

    [Fact]
    public async Task Calidad_ConRechazoParcial_IngresaSoloUnidadesAprobadas()
    {
        await using var sesion = ErpTestSession.Create(Ids.AdminId);
        var stockAntes = await StockAsync(sesion, Ids.SimpleVariantId);

        var oc = await sesion.Ordenes.Create(new CreateOrdenCompraRequest
        {
            ProveedorId = Ids.SupplierId,
            Detalles =
            [
                new CreateDetalleOrdenCompraRequest
                {
                    ProductoVarianteId = Ids.SimpleVariantId,
                    Cantidad = 10,
                    CostoUnitario = 9_000m
                }
            ]
        }, CancellationToken.None);

        await sesion.Ordenes.Aprobar(oc.Value.Id, Ids.AdminId, null, CancellationToken.None);
        var detalleId = oc.Value.Detalles.Single().Id;

        var recepcion = await sesion.Recepciones.Crear(new CreateRecepcionRequest
        {
            OrdenCompraId = oc.Value.Id,
            BodegaId = Ids.WarehouseId,
            Detalles =
            [
                new DetalleRecepcionRequest
                {
                    DetalleOrdenCompraId = detalleId,
                    ProductoVarianteId = Ids.SimpleVariantId,
                    CantidadEsperada = 10,
                    CantidadRecibida = 10
                }
            ]
        }, Ids.AdminId, CancellationToken.None);
        Assert.True(recepcion.IsSuccess, recepcion.Error.Message);

        var calidad = await sesion.Calidad.Create(new CreateQualityReviewRequest
        {
            OrdenCompraId = oc.Value.Id,
            RecepcionId = recepcion.Value.Id,
            Items =
            [
                new QualityReviewItemRequest
                {
                    DetalleOrdenCompraId = detalleId,
                    ProductoVarianteId = Ids.SimpleVariantId,
                    CantidadRecibida = 10,
                    CantidadAprobada = 7,
                    CantidadRechazada = 3,
                    MotivoRechazo = "Empaque roto"
                }
            ]
        }, CancellationToken.None);
        Assert.True(calidad.IsSuccess, calidad.Error.Message);

        var aprobacion = await sesion.Calidad.Aprobar(new AprobarQualityReviewRequest
        {
            QualityReviewId = calidad.Value.Id,
            BodegaId = Ids.WarehouseId
        }, Ids.AdminId, CancellationToken.None);

        Assert.True(aprobacion.IsSuccess, aprobacion.Error.Message);
        Assert.Equal(stockAntes + 7, await StockAsync(sesion, Ids.SimpleVariantId));
    }

    private async Task<int> StockAsync(ErpTestSession sesion, int varianteId)
        => await sesion.Db.WarehouseStock
            .AsNoTracking()
            .Where(s => s.WarehouseId == Ids.WarehouseId && s.ProductoVarianteId == varianteId)
            .Select(s => s.CurrentStock)
            .SingleAsync();
}
