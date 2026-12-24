using ERP.DATA.Repositories;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using ERP.TRAN.CrossLayers.API.Inventario.Warehouse.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Clients.Enums;
using ERP.TRAN.CrossLayers.API.Stores.Enums;
using ERP.TRAN.CrossLayers.API.Users.Enums;
using ERP.TRAN.CrossLayers.Core.Agreggates;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.Stores;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.WarehouseInventory;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Sales;
using ERP.TRAN.CrossLayers.Core.Agreggates.Traceability;
using Microsoft.EntityFrameworkCore;

namespace ERP.Tests.Integration;

/// <summary>Datos base compartidos por las pruebas de integración.</summary>
public sealed record SeedIds(
    int AdminId,
    int Cashier1Id,
    int Cashier2Id,
    int StoreId,
    int WarehouseId,
    int TerminalId,
    int Terminal2Id,
    int MarcaId,
    int SimpleProductBaseId,
    int SimpleVariantId,
    int SerialProductBaseId,
    int SerialVariantId,
    int ClientId,
    int SupplierId,
    IReadOnlyList<string> SerialNumbers);

public static class TestDataSeeder
{
    public static async Task<SeedIds> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var now = DateTime.UtcNow;

        await using var db = PostgresTestDatabase.CreateContext();

        var store = new Store
        {
            Name = $"Tienda Test {suffix}",
            IsMainStore = true,
            Type = StoreType.Principal,
            CreatedBy = 1,
            CreatedAt = now
        };
        db.Store.Add(store);

        var warehouse = new Warehouse
        {
            Code = $"WH-{suffix}",
            Name = $"Bodega Test {suffix}",
            Type = WarehouseType.Principal,
            Status = WarehouseStatus.OnInventory,
            Store = store,
            CreatedBy = 1,
            CreatedAt = now
        };
        db.Warehouse.Add(warehouse);
        await db.SaveChangesAsync();

        var admin = NewUser($"admin-{suffix}", "Admin", UserRole.Admin, store.Id, now);
        var cashier1 = NewUser($"cajero1-{suffix}", "Cajero Uno", UserRole.Cashier, store.Id, now);
        var cashier2 = NewUser($"cajero2-{suffix}", "Cajero Dos", UserRole.Cashier, store.Id, now);
        db.Usuarios.AddRange(admin, cashier1, cashier2);
        await db.SaveChangesAsync();

        db.UsuarioStores.AddRange(
            new UsuarioStore { UsuarioId = cashier1.Id, StoreId = store.Id, IsDefault = true },
            new UsuarioStore { UsuarioId = cashier2.Id, StoreId = store.Id, IsDefault = true });

        var terminal = new PosTerminal
        {
            Name = $"Caja Test {suffix}",
            Code = $"CP-{suffix}",
            Prefix = $"T{suffix}",
            Store = store,
            Warehouse = warehouse,
            IsActive = true,
            CreatedBy = 1,
            CreatedAt = now
        };

        // Segunda caja: permite validar que un cajero puede abrir su propia caja
        // sin estar obligado a cerrar la caja abierta de otro cajero.
        var terminal2 = new PosTerminal
        {
            Name = $"Caja Test 2 {suffix}",
            Code = $"CP2-{suffix}",
            Prefix = $"T2{suffix}",
            Store = store,
            Warehouse = warehouse,
            IsActive = true,
            CreatedBy = 1,
            CreatedAt = now
        };
        db.PosTerminals.AddRange(terminal, terminal2);

        var marca = new Marca
        {
            Nombre = $"Marca Test {suffix}",
            Activa = true,
            CreatedBy = 1,
            CreatedAt = now
        };
        db.Marca.Add(marca);

        var simpleBase = new ProductoBase
        {
            Code = $"SIMPLE-{suffix}",
            Name = "Producto sin serial (test)",
            Marca = marca,
            CostoUnitario = 10_000m,
            PrecioVenta = 20_000m,
            PorcentajeIVA = 0m,
            ExentoIVA = true,
            RequiereSerial = false,
            BaseStatus = ProductoBaseStatus.Active,
            CreatedBy = 1,
            CreatedAt = now
        };

        var serialBase = new ProductoBase
        {
            Code = $"SERIAL-{suffix}",
            Name = "Producto serializado (test)",
            Marca = marca,
            CostoUnitario = 30_000m,
            PrecioVenta = 50_000m,
            PorcentajeIVA = 0m,
            ExentoIVA = true,
            RequiereSerial = true,
            BaseStatus = ProductoBaseStatus.Active,
            CreatedBy = 1,
            CreatedAt = now
        };

        db.ProductoBase.AddRange(simpleBase, serialBase);
        await db.SaveChangesAsync();

        var simpleVariant = new ProductoVariante
        {
            ProductoBaseId = simpleBase.Id,
            SKU = $"SIMPLE-{suffix}-V1",
            Status = ProductoVarianteStatus.Active,
            CreatedBy = 1,
            CreatedAt = now
        };

        var serialVariant = new ProductoVariante
        {
            ProductoBaseId = serialBase.Id,
            SKU = $"SERIAL-{suffix}-V1",
            Status = ProductoVarianteStatus.Active,
            CreatedBy = 1,
            CreatedAt = now
        };

        db.ProductoVariantes.AddRange(simpleVariant, serialVariant);
        await db.SaveChangesAsync();

        db.WarehouseStock.AddRange(
            new WarehouseStock
            {
                WarehouseId = warehouse.Id,
                ProductoVarianteId = simpleVariant.Id,
                CurrentStock = 100,
                StockReservado = 0,
                StockMinimo = 0,
                StockMaximo = 1000,
                FechaActualizacion = now,
                CreatedBy = 1,
                CreatedAt = now
            },
            new WarehouseStock
            {
                WarehouseId = warehouse.Id,
                ProductoVarianteId = serialVariant.Id,
                CurrentStock = 5,
                StockReservado = 0,
                StockMinimo = 0,
                StockMaximo = 100,
                FechaActualizacion = now,
                CreatedBy = 1,
                CreatedAt = now
            });

        var serials = Enumerable.Range(1, 5).Select(i => $"SER-{suffix}-{i}").ToList();
        foreach (var (serial, index) in serials.Select((s, i) => (s, i)))
        {
            db.UnidadesProductos.Add(new UnidadProducto
            {
                ProductoVarianteId = serialVariant.Id,
                BodegaId = warehouse.Id,
                SerialNumber = serial,
                Status = ERP.TRAN.CrossLayers.API.Inventario.UnidadProducto.Enums.UnidadProductoStatus.Available,
                UbicacionFisica = "Rack Test",
                CreatedBy = 1,
                // Fechas crecientes para que FIFO sea determinista.
                CreatedAt = now.AddSeconds(index)
            });
        }

        var client = new Client
        {
            Name = $"Cliente Test {suffix}",
            DniType = DniType.cc,
            IdentificationNumber = (Math.Abs(Guid.NewGuid().GetHashCode() % 900_000_000) + 100_000_000).ToString(),
            City = "Bucaramanga"
        };
        db.Clients.Add(client);

        var supplier = new Proveedor
        {
            Name = $"Proveedor Test {suffix}",
            Nit = $"8{suffix.PadLeft(8, '0')}",
            IsActive = true,
            CreatedBy = 1,
            CreatedAt = now
        };
        db.Supplier.Add(supplier);

        db.Parametros.Add(new Parametros
        {
            Nit = "900000000",
            RazonSocial = "ERP Test",
            ForzarFifoEstricto = false
        });

        await db.SaveChangesAsync();

        return new SeedIds(
            admin.Id,
            cashier1.Id,
            cashier2.Id,
            store.Id,
            warehouse.Id,
            terminal.Id,
            terminal2.Id,
            marca.Id,
            simpleBase.Id,
            simpleVariant.Id,
            serialBase.Id,
            serialVariant.Id,
            client.Id,
            supplier.Id,
            serials);
    }

    private static Usuario NewUser(string emailPrefix, string nombre, UserRole role, int storeId, DateTime now)
        => new()
        {
            Email = $"{emailPrefix}@test.local",
            PrimerNombre = nombre,
            PrimerAPellido = "Test",
            PasswordHash = "hash-de-prueba",
            Role = role,
            IsActive = true,
            StoreId = storeId,
            CreatedBy = 1,
            CreatedAt = now
        };
}
