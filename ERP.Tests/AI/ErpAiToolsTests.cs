using ERP.DATA.Repositories;
using ERP.DATA.Services.AIService;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Enums;
using ERP.TRAN.CrossLayers.Core.Agreggates.Payments;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.WarehouseInventory;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Xunit;

namespace ERP.Tests.AI;

public class ErpAiToolsTests
{
    [Fact]
    public async Task ConsultarStockAsync_SkuExistente_SumaYDesglosaPorBodega()
    {
        var baseDatos = Guid.NewGuid().ToString();
        await using (var seed = CreateContext(baseDatos))
        {
            var producto = NewProducto("POLO-ROJ-M");
            var bodega1 = new Warehouse { Code = "B1", Name = "Principal", StoreId = 1 };
            var bodega2 = new Warehouse { Code = "B2", Name = "Sucursal", StoreId = 1 };

            seed.ProductoBase.Add(producto);
            seed.Warehouse.AddRange(bodega1, bodega2);
            await seed.SaveChangesAsync();

            seed.WarehouseStock.AddRange(
                new WarehouseStock
                {
                    WarehouseId = bodega1.Id,
                    ProductoVarianteId = producto.Variantes.First().Id,
                    CurrentStock = 10,
                    StockReservado = 2,
                    StockMinimo = 10,
                    RowVersion = [1]
                },
                new WarehouseStock
                {
                    WarehouseId = bodega2.Id,
                    ProductoVarianteId = producto.Variantes.First().Id,
                    CurrentStock = 5,
                    StockReservado = 0,
                    StockMinimo = 0,
                    RowVersion = [1]
                });
            await seed.SaveChangesAsync();
        }

        var tools = CreateTools(baseDatos);

        var resultado = await tools.ConsultarStockAsync("  POLO-ROJ-M  ");

        Assert.True(resultado.Encontrado);
        Assert.Equal("POLO-ROJ-M", resultado.Sku);
        Assert.Equal("Polo rojo talla M", resultado.Producto);
        Assert.Equal(15, resultado.FisicoTotal);
        Assert.Equal(2, resultado.ReservadoTotal);
        Assert.Equal(13, resultado.DisponibleTotal);
        Assert.Equal(2, resultado.Bodegas.Count);

        var principal = resultado.Bodegas.Single(b => b.Bodega == "Principal");
        Assert.Equal(10, principal.Fisico);
        Assert.Equal(8, principal.Disponible);
        Assert.True(principal.BajoMinimo);

        var sucursal = resultado.Bodegas.Single(b => b.Bodega == "Sucursal");
        Assert.Equal(5, sucursal.Disponible);
        Assert.False(sucursal.BajoMinimo);
    }

    [Fact]
    public async Task ConsultarStockAsync_SkuInexistente_DevuelveMensajeSinExcepcion()
    {
        var tools = CreateTools(Guid.NewGuid().ToString());

        var resultado = await tools.ConsultarStockAsync("NO-EXISTE");

        Assert.False(resultado.Encontrado);
        Assert.Contains("NO-EXISTE", resultado.Mensaje);
        Assert.Empty(resultado.Bodegas);
    }

    [Fact]
    public async Task ConsultarStockAsync_SkuVacio_DevuelveMensaje()
    {
        var tools = CreateTools(Guid.NewGuid().ToString());

        var resultado = await tools.ConsultarStockAsync("   ");

        Assert.False(resultado.Encontrado);
        Assert.NotNull(resultado.Mensaje);
    }

    [Fact]
    public async Task VentasDelDiaAsync_SumaSoloCompletadasDelDiaLocal()
    {
        var baseDatos = Guid.NewGuid().ToString();
        await SeedVentas(baseDatos);
        var tools = CreateTools(baseDatos);

        // Zona horaria -5: el día local 2026-03-10 va de 05:00Z a 05:00Z del día siguiente.
        var resultado = await tools.VentasDelDiaAsync("2026-03-10");

        Assert.Null(resultado.Mensaje);
        Assert.Equal("2026-03-10", resultado.Fecha);
        Assert.Equal(2, resultado.CantidadVentas);
        Assert.Equal(150m, resultado.TotalVendido);
        Assert.Equal(75m, resultado.TicketPromedio);
    }

    [Fact]
    public async Task VentasDelDiaAsync_AgrupaPorMetodoDePagoYOrdena()
    {
        var baseDatos = Guid.NewGuid().ToString();
        await SeedVentas(baseDatos);
        var tools = CreateTools(baseDatos);

        var resultado = await tools.VentasDelDiaAsync("2026-03-10");

        Assert.Equal(2, resultado.PorMetodoPago.Count);

        var efectivo = resultado.PorMetodoPago[0];
        Assert.Equal("Efectivo", efectivo.Metodo);
        Assert.Equal(110m, efectivo.Total);
        Assert.Equal(2, efectivo.CantidadPagos);

        var tarjeta = resultado.PorMetodoPago[1];
        Assert.Equal("Tarjeta crédito", tarjeta.Metodo);
        Assert.Equal(40m, tarjeta.Total);
    }

    [Fact]
    public async Task VentasDelDiaAsync_IncluyeProductosMasVendidos()
    {
        var baseDatos = Guid.NewGuid().ToString();
        await SeedVentas(baseDatos);
        var tools = CreateTools(baseDatos);

        var resultado = await tools.VentasDelDiaAsync("2026-03-10");

        var masVendido = Assert.Single(resultado.ProductosMasVendidos);
        Assert.Equal("POLO-ROJ-M", masVendido.Sku);
        Assert.Equal("Polo rojo talla M", masVendido.Producto);
        Assert.Equal(5, masVendido.Unidades);
        Assert.Equal(150m, masVendido.Total);
    }

    [Fact]
    public async Task VentasDelDiaAsync_DiaSinVentas_DevuelveCeros()
    {
        var tools = CreateTools(Guid.NewGuid().ToString());

        var resultado = await tools.VentasDelDiaAsync("2026-03-10");

        Assert.Equal(0, resultado.CantidadVentas);
        Assert.Equal(0m, resultado.TotalVendido);
        Assert.Equal(0m, resultado.TicketPromedio);
        Assert.Empty(resultado.PorMetodoPago);
        Assert.Empty(resultado.ProductosMasVendidos);
    }

    [Fact]
    public async Task VentasDelDiaAsync_FechaInvalida_DevuelveMensaje()
    {
        var tools = CreateTools(Guid.NewGuid().ToString());

        var resultado = await tools.VentasDelDiaAsync("mañana");

        Assert.NotNull(resultado.Mensaje);
        Assert.Contains("yyyy-MM-dd", resultado.Mensaje);
        Assert.Equal(0, resultado.CantidadVentas);
    }

    [Fact]
    public void CrearHerramientas_ExponeLasDosHerramientas()
    {
        var tools = CreateTools(Guid.NewGuid().ToString());

        var funciones = tools.CrearHerramientas().OfType<AIFunction>().ToList();

        Assert.Equal(2, funciones.Count);
        Assert.Contains(funciones, f => f.Name == ErpAiTools.ConsultarStock);
        Assert.Contains(funciones, f => f.Name == ErpAiTools.VentasDelDia);
        Assert.All(funciones, f => Assert.False(string.IsNullOrWhiteSpace(f.Description)));
    }

    [Fact]
    public void CrearHerramientas_NoExponeElCancellationTokenEnElEsquema()
    {
        var tools = CreateTools(Guid.NewGuid().ToString());

        var consultarStock = tools.CrearHerramientas()
            .OfType<AIFunction>()
            .Single(f => f.Name == ErpAiTools.ConsultarStock);

        var esquema = consultarStock.JsonSchema.ToString();

        Assert.Contains("sku", esquema);
        Assert.DoesNotContain("cancellationToken", esquema);
    }

    [Fact]
    public async Task ConsultarStockAsync_InvocadaComoAIFunction_ResuelveArgumentos()
    {
        var baseDatos = Guid.NewGuid().ToString();
        await using (var seed = CreateContext(baseDatos))
        {
            seed.ProductoBase.Add(NewProducto("SKU-1"));
            await seed.SaveChangesAsync();
        }

        var tools = CreateTools(baseDatos);

        var funcion = tools.CrearHerramientas()
            .OfType<AIFunction>()
            .Single(f => f.Name == ErpAiTools.ConsultarStock);

        var resultado = await funcion.InvokeAsync(
            new AIFunctionArguments(new Dictionary<string, object?> { ["sku"] = "SKU-1" }));

        // AIFunctionFactory serializa el resultado a JSON por defecto.
        Assert.NotNull(resultado);
        var stock = System.Text.Json.JsonSerializer.Deserialize<ERP.TRAN.CrossLayers.API.AI.Tools.Responses.StockSkuResultado>(
            resultado!.ToString()!,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

        Assert.NotNull(stock);
        Assert.True(stock.Encontrado);
        Assert.Equal("SKU-1", stock.Sku);
    }

    private static ErpAiTools CreateTools(string baseDatos, int offsetHoras = -5) =>
        new(
            TestDbContextFactory.InMemory(baseDatos),
            Options.Create(new AiOptions { ZonaHorariaOffsetHoras = offsetHoras }));

    private static MainDataContext CreateContext(string baseDatos) =>
        TestDbContextFactory.InMemory(baseDatos).CreateDbContext();

    private static ProductoBase NewProducto(string sku)
    {
        var producto = new ProductoBase
        {
            Code = "POLO",
            Name = "Polo rojo talla M",
            PrecioVenta = 50m
        };

        producto.Variantes.Add(new ProductoVariante
        {
            SKU = sku,
            Status = ProductoVarianteStatus.Active,
            IsActive = true
        });

        return producto;
    }

    private static async Task SeedVentas(string baseDatos)
    {
        await using var seed = CreateContext(baseDatos);

        var producto = NewProducto("POLO-ROJ-M");
        seed.ProductoBase.Add(producto);
        await seed.SaveChangesAsync();

        var varianteId = producto.Variantes.First().Id;

        var diaLocal = new DateTime(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc);

        var ventaA = NewSale("V-A", 100m, SaleStatus.Completed, diaLocal.AddHours(15));  // 10:00 local
        var ventaB = NewSale("V-B", 50m, SaleStatus.Completed, diaLocal.AddHours(21));   // 21:00 local (02:00Z del día 11)
        var ventaC = NewSale("V-C", 999m, SaleStatus.Completed, diaLocal.AddHours(30));  // 06:00Z del día 11 = día local 11
        var ventaD = NewSale("V-D", 777m, SaleStatus.Cancelled, diaLocal.AddHours(16));

        seed.Sales.AddRange(ventaA, ventaB, ventaC, ventaD);
        await seed.SaveChangesAsync();

        seed.SalePayments.AddRange(
            NewPayment(ventaA, PaymentMethod.Cash, 60m),
            NewPayment(ventaA, PaymentMethod.CreditCard, 40m),
            NewPayment(ventaB, PaymentMethod.Cash, 50m),
            NewPayment(ventaC, PaymentMethod.Cash, 999m),
            NewPayment(ventaD, PaymentMethod.Cash, 777m));

        seed.SaleLineItems.AddRange(
            NewLine(ventaA, varianteId, 2, 60m),
            NewLine(ventaA, varianteId, 1, 40m),
            NewLine(ventaB, varianteId, 2, 50m),
            NewLine(ventaC, varianteId, 10, 999m));

        await seed.SaveChangesAsync();
    }

    private static Sale NewSale(string numero, decimal total, SaleStatus status, DateTime createdAt) =>
        new()
        {
            SaleNumber = numero,
            ClientId = 1,
            WarehouseId = 1,
            StoreId = 1,
            Status = status,
            Total = total,
            CreatedAt = createdAt
        };

    private static SalePayment NewPayment(Sale sale, PaymentMethod metodo, decimal monto) =>
        new()
        {
            SaleId = sale.Id,
            Method = metodo,
            Amount = monto,
            PaidAt = sale.CreatedAt
        };

    private static SaleLineItem NewLine(Sale sale, int varianteId, int cantidad, decimal total) =>
        new()
        {
            SaleId = sale.Id,
            ProductoVarianteId = varianteId,
            Quantity = cantidad,
            UnitPrice = cantidad == 0 ? 0 : total / cantidad,
            LineTotal = total
        };
}
