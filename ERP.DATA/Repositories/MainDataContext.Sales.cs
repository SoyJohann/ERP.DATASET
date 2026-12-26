using ERP.TRAN.CrossLayers.Core.Agreggates.Payments;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Compras.Recepciones;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.WarehouseInventory;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Sales;
using Microsoft.EntityFrameworkCore;

namespace ERP.DATA.Repositories;

public partial class MainDataContext
{
    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Client>(e =>
        {
            e.ToTable("Clients");
            e.HasKey(c => c.Id);
            e.Property(c => c.Name).HasMaxLength(200).IsRequired();
            e.Property(c => c.IdentificationNumber).HasMaxLength(50).IsRequired();
            e.HasIndex(c => c.IdentificationNumber).IsUnique();
        });

        modelBuilder.Entity<Sale>(e =>
        {
            e.ToTable("Sales");
            e.HasKey(s => s.Id);
            e.Property(s => s.SaleNumber).HasMaxLength(50).IsRequired();
            e.Property(s => s.Version).IsRowVersion();
            e.HasIndex(s => s.SaleNumber).IsUnique();
            e.HasOne(s => s.Client).WithMany().HasForeignKey(s => s.ClientId);
            e.HasOne(s => s.Warehouse).WithMany().HasForeignKey(s => s.WarehouseId);
            e.HasOne(s => s.Store).WithMany().HasForeignKey(s => s.StoreId);
        });

        modelBuilder.Entity<SaleLineItem>(e =>
        {
            e.ToTable("SaleLineItems");
            e.HasKey(l => l.Id);

            // Relación con la Venta (Cascada al eliminar la venta)
            e.HasOne(l => l.Sale)
                .WithMany(s => s.Lines)
                .HasForeignKey(l => l.SaleId)
                .OnDelete(DeleteBehavior.Cascade);

            // Relación obligatoria con la Variante del Producto
            e.HasOne(l => l.ProductoVariante)
                .WithMany()
                .HasForeignKey(l => l.ProductoVarianteId)
                .OnDelete(DeleteBehavior.Restrict); // Evita borrados accidentales de variantes con ventas históricas

            // Relación opcional con la Unidad Específica (para productos serializados / garantías)
            e.HasOne(l => l.UnidadProducto)
                .WithMany()
                .HasForeignKey(l => l.UnidadProductoId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Movement>(entity =>
        {
            // Configuración para la bodega de origen
            entity.HasOne(m => m.OrigenWarehouse)
                .WithMany()
                .HasForeignKey(m => m.OrigenWarehouseId)
                .OnDelete(DeleteBehavior.Restrict);

            // Configuración para la bodega de destino
            // (permite nulos por si es entrada/salida simple)
            entity.HasOne(m => m.DestinationWarehouse)
                .WithMany()
                .HasForeignKey(m => m.DestinationWarehouseId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(m => m.ProductoVariante)
                .WithMany(p => p.Movimientos)
                .HasForeignKey(m => m.ProductoVarianteId)
                .OnDelete(DeleteBehavior.Restrict);

            // Token de concurrencia optimista para proteger RemainingQuantity (FIFO).
            entity.Property(m => m.RowVersion)
                .IsRowVersion()
                .IsConcurrencyToken();
        });

        modelBuilder.Entity<MovementConsumption>(entity =>
        {
            entity.ToTable("MovementConsumptions");
            entity.HasKey(c => c.Id);

            entity.HasOne(c => c.ExitMovement)
                .WithMany()
                .HasForeignKey(c => c.ExitMovementId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(c => c.EntryMovement)
                .WithMany()
                .HasForeignKey(c => c.EntryMovementId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UnidadProducto>(entity =>
        {
            entity.ToTable("UnidadesProductos");
            entity.HasKey(e => e.Id);

            // Token de concurrencia optimista: evita doble venta del mismo serial.
            entity.Property(e => e.RowVersion)
                .IsRowVersion()
                .IsConcurrencyToken();
        });

        modelBuilder.Entity<SaleReturn>(e =>
        {
            e.ToTable("SaleReturns");
            e.HasKey(r => r.Id);
            e.Property(r => r.Motivo).HasMaxLength(500).IsRequired();
            e.HasOne(r => r.Sale).WithMany().HasForeignKey(r => r.SaleId);
        });

        modelBuilder.Entity<PosShift>(e =>
        {
            e.ToTable("PosShifts");
            e.HasKey(s => s.Id);
            e.Property(s => s.Version).IsRowVersion();
        });

        modelBuilder.Entity<SalePayment>(e =>
        {
            e.ToTable("SalePayments");
            e.HasKey(p => p.Id);

            e.Property(p => p.IdempotencyKey).HasMaxLength(100);

            // Idempotencia a nivel de base de datos: la misma clave no puede
            // registrarse dos veces para la misma venta. En PostgreSQL los NULL
            // no chocan entre sí, así que los pagos sin clave siguen permitidos.
            e.HasIndex(p => new { p.SaleId, p.IdempotencyKey })
                .IsUnique()
                .HasDatabaseName("IX_SalePayments_SaleId_IdempotencyKey");

            // El turno que recibe el pago/abono no se elimina mientras existan pagos.
            e.HasOne(p => p.PosShift)
                .WithMany()
                .HasForeignKey(p => p.PosShiftId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DocumentoElectronico>(e =>
        {
            e.ToTable("DocumentosElectronicos");
            e.HasKey(d => d.Id);
            e.Property(d => d.ReferenceCode).HasMaxLength(60).IsRequired();
            e.HasIndex(d => d.ReferenceCode).IsUnique();
            e.Property(d => d.RowVersion).IsRowVersion().IsConcurrencyToken();
            e.HasOne(d => d.Venta).WithMany().HasForeignKey(d => d.VentaId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WarehouseStock>(entity =>
        {
            entity.ToTable("WarehouseStock");
            entity.HasKey(e => e.Id);

            // ✅ Configurar control de concurrencia
            entity.Property(e => e.RowVersion)
                .IsRowVersion()
                .IsConcurrencyToken();

            // Índice único
            entity.HasIndex(e => new { e.WarehouseId, e.ProductoVarianteId })
                .IsUnique()
                .HasDatabaseName("IX_WarehouseStock_WarehouseVariant_Unique");

            entity.Property(e => e.CurrentStock).IsRequired();
            entity.Property(e => e.StockReservado).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.FechaActualizacion).IsRequired();

            entity.HasOne(e => e.Warehouse)
                .WithMany(w => w.StockProductos)
                .HasForeignKey(e => e.WarehouseId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.ProductoVariante)
                .WithMany(p => p.Stocks)
                .HasForeignKey(e => e.ProductoVarianteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.Property(e => e.CreatedAt).IsRequired();
            entity.Property(e => e.CreatedBy).IsRequired();
            entity.Property(e => e.UpdatedAt).IsRequired(false);
        });

        modelBuilder.Entity<ProductoVariante>(entity =>
        {
            entity.Property(v => v.CodigoProveedor).HasMaxLength(100);
            entity.HasIndex(v => v.CodigoProveedor);
        });

        modelBuilder.Entity<UnidadRecepcionCompra>(entity =>
        {
            entity.ToTable("UnidadesRecepcionCompra");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.SerialNumber).HasMaxLength(200).IsRequired();
            entity.HasIndex(e => e.SerialNumber);
            entity.HasIndex(e => e.RecepcionCompraId);

            entity.HasOne(e => e.RecepcionCompra)
                .WithMany(r => r.Unidades)
                .HasForeignKey(e => e.RecepcionCompraId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.DetalleRecepcionCompra)
                .WithMany(d => d.Unidades)
                .HasForeignKey(e => e.DetalleRecepcionCompraId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.DetalleOrdenCompra)
                .WithMany()
                .HasForeignKey(e => e.DetalleOrdenCompraId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.ProductoVariante)
                .WithMany()
                .HasForeignKey(e => e.ProductoVarianteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.QualityReview)
                .WithMany(q => q.UnidadesRecepcionadas)
                .HasForeignKey(e => e.QualityReviewId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.UnidadProducto)
                .WithMany()
                .HasForeignKey(e => e.UnidadProductoId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}