using System.Globalization;
using ERP.DATA.Services.Inventario.ProveedorService;
using ERP.TRAN.CrossLayers.API.Inventario.OrdenDeCompra.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Responses;
using Microsoft.AspNetCore.Components;

namespace ERP.DATASET.Components.Pages.Inventario.Compras;

public partial class CrearOrdenCompra
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-CO");

    private readonly List<LineaOrdenForm> Lineas = [new()];
    private List<ProveedorSummaryDto> Proveedores = [];
    private List<VarianteOpcion> Productos = [];
    private List<ProductoBaseOpcion> ProductosBase = [];
    private int ProveedorId;
    private string? Observacion;
    private bool Cargando = true;
    private bool Guardando;
    private string? Error;

    // Modales de creación rápida
    private LineaOrdenForm? LineaEnEdicion;
    private bool MostrarModalVariante, MostrarModalProducto, GuardandoModal;
    private string? ErrorModal;
    private VarianteRapidaForm VarianteRapida = new();
    private ProductoRapidoForm ProductoRapido = new();

    protected override async Task OnInitializedAsync()
    {
        Proveedores = await ProveedoresService.ListAsync(new ListProveedorRequest(1, -1), default);
        await RecargarProductosAsync();
        Cargando = false;
    }

    private async Task RecargarProductosAsync()
    {
        var productos = await ProductosManager.ListAsync(new ListProductRequest { PageSize = -1 }, null, null, null, default);
        var productosLista = productos.ToList();

        Productos = productosLista
            .SelectMany(p => p.ProductoVariantes
                .Where(v => v.Id is > 0)
                .Select(v => new VarianteOpcion(
                    v.Id ?? 0,
                    p.Id ?? 0,
                    p.Nombre,
                    v.CodigoVariante ?? p.Codigo,
                    v.Atributos,
                    v.CostoUnitario ?? p.CostoUnitario,
                    v.PrecioVenta ?? p.PrecioVenta,
                    p.RequiereSerial,
                    p.EsPerecedero,
                    p.Codigo,
                    v.CodigoBarras,
                    v.CodigoProveedor)))
            .OrderBy(v => v.Nombre)
            .ThenBy(v => v.Sku)
            .ToList();

        ProductosBase = productosLista
            .Where(p => p.Id is > 0)
            .Select(p => new ProductoBaseOpcion(
                p.Id ?? 0,
                p.Codigo,
                p.Nombre,
                p.PrecioVenta,
                p.CostoUnitario,
                p.RequiereSerial,
                p.EsPerecedero))
            .OrderBy(p => p.Nombre)
            .ToList();
    }

    private VarianteOpcion? GetVariante(int varianteId) =>
        varianteId > 0 ? Productos.FirstOrDefault(p => p.Id == varianteId) : null;

    private List<VarianteOpcion> OpcionesParaLinea(LineaOrdenForm linea)
    {
        var term = linea.Busqueda?.Trim().ToLowerInvariant();
        IEnumerable<VarianteOpcion> query = Productos;

        if (!string.IsNullOrWhiteSpace(term))
        {
            query = query.Where(v => v.Coincide(term));
        }

        var resultado = query.ToList();
        var seleccionada = GetVariante(linea.ProductoVarianteId);
        if (seleccionada is not null && resultado.All(v => v.Id != seleccionada.Id))
            resultado.Insert(0, seleccionada);

        return resultado;
    }

    private string FormatCurrency(decimal value) => "$" + value.ToString("#,##0.##", Cultura);

    private string FormatMargin(VarianteOpcion variante)
    {
        if (variante.PrecioVenta <= 0) return "Sin precio de venta";
        var margen = variante.PrecioVenta - variante.CostoUnitario;
        var porcentaje = margen / variante.PrecioVenta * 100m;
        return $"{FormatCurrency(margen)} ({porcentaje:0.#}%)";
    }

    private void AgregarLinea() => Lineas.Add(new());
    private void EliminarLinea(LineaOrdenForm linea) => Lineas.Remove(linea);

    // === Variante rápida ===
    private void AbrirModalVariante(LineaOrdenForm linea)
    {
        LineaEnEdicion = linea;
        ErrorModal = null;
        var seleccionada = GetVariante(linea.ProductoVarianteId);
        VarianteRapida = new VarianteRapidaForm { ProductoBaseId = seleccionada?.ProductoBaseId ?? 0 };
        if (seleccionada is not null)
            AplicarDefaultsProductoBase(seleccionada.ProductoBaseId);
        MostrarModalVariante = true;
    }

    private void OnProductoBaseCambiado() => AplicarDefaultsProductoBase(VarianteRapida.ProductoBaseId);

    private void AplicarDefaultsProductoBase(int productoBaseId)
    {
        var baseProducto = ProductosBase.FirstOrDefault(p => p.Id == productoBaseId);
        if (baseProducto is null) return;
        VarianteRapida.PrecioVenta = baseProducto.PrecioVenta;
        VarianteRapida.CostoUnitario = baseProducto.CostoUnitario;
    }

    private void CerrarModalVariante()
    {
        MostrarModalVariante = false;
        ErrorModal = null;
    }

    private async Task GuardarVarianteRapida()
    {
        ErrorModal = null;
        if (VarianteRapida.ProductoBaseId <= 0)
        {
            ErrorModal = "Selecciona el producto base al que pertenece la variante.";
            return;
        }

        if (string.IsNullOrWhiteSpace(VarianteRapida.Sku))
        {
            ErrorModal = "El SKU de la variante es obligatorio.";
            return;
        }

        GuardandoModal = true;
        try
        {
            var creada = await ProductosManager.CrearVarianteRapidaAsync(new CrearVarianteRapidaRequest
            {
                ProductoBaseId = VarianteRapida.ProductoBaseId,
                Sku = VarianteRapida.Sku,
                Atributos = VarianteRapida.Atributos,
                CodigoBarras = VarianteRapida.CodigoBarras,
                CodigoProveedor = VarianteRapida.CodigoProveedor,
                PrecioVenta = VarianteRapida.PrecioVenta,
                CostoUnitario = VarianteRapida.CostoUnitario
            }, default);

            await AsignarVarianteCreadaAsync(creada);
            CerrarModalVariante();
        }
        catch (Exception ex)
        {
            ErrorModal = ex.Message;
        }
        finally
        {
            GuardandoModal = false;
        }
    }

    // === Producto rápido ===
    private void AbrirModalProducto(LineaOrdenForm linea)
    {
        LineaEnEdicion = linea;
        ErrorModal = null;
        ProductoRapido = new ProductoRapidoForm();
        MostrarModalProducto = true;
    }

    private void CerrarModalProducto()
    {
        MostrarModalProducto = false;
        ErrorModal = null;
    }

    private async Task GuardarProductoRapido()
    {
        ErrorModal = null;
        if (string.IsNullOrWhiteSpace(ProductoRapido.Nombre) || string.IsNullOrWhiteSpace(ProductoRapido.Codigo))
        {
            ErrorModal = "Nombre y código base del producto son obligatorios.";
            return;
        }

        if (string.IsNullOrWhiteSpace(ProductoRapido.Sku))
        {
            ErrorModal = "El SKU de la primera variante es obligatorio.";
            return;
        }

        GuardandoModal = true;
        try
        {
            var creada = await ProductosManager.CrearProductoRapidoAsync(new CrearProductoRapidoRequest
            {
                Codigo = ProductoRapido.Codigo,
                Nombre = ProductoRapido.Nombre,
                RequiereSerial = ProductoRapido.RequiereSerial,
                EsPerecedero = ProductoRapido.EsPerecedero,
                PrecioVenta = ProductoRapido.PrecioVenta ?? 0m,
                CostoUnitario = ProductoRapido.CostoUnitario ?? 0m,
                ProveedorId = ProveedorId > 0 ? ProveedorId : null,
                Sku = ProductoRapido.Sku,
                Atributos = ProductoRapido.Atributos,
                CodigoBarras = ProductoRapido.CodigoBarras,
                CodigoProveedor = ProductoRapido.CodigoProveedor
            }, default);

            await AsignarVarianteCreadaAsync(creada);
            CerrarModalProducto();
        }
        catch (Exception ex)
        {
            ErrorModal = ex.Message;
        }
        finally
        {
            GuardandoModal = false;
        }
    }

    private async Task AsignarVarianteCreadaAsync(ProductoVarianteDetailDto creada)
    {
        await RecargarProductosAsync();
        if (LineaEnEdicion is not null && creada.Id is int varianteId)
        {
            LineaEnEdicion.ProductoVarianteId = varianteId;
            LineaEnEdicion.Busqueda = null;
            var variante = GetVariante(varianteId);
            if (variante is not null && LineaEnEdicion.CostoUnitario == 0)
            {
                LineaEnEdicion.CostoUnitario = variante.CostoUnitario;
            }
        }
    }

    private async Task Guardar()
    {
        Error = null;
        if (ProveedorId <= 0 || Lineas.Count == 0 || Lineas.Any(l => l.ProductoVarianteId <= 0 || l.Cantidad <= 0 || l.CostoUnitario < 0))
        {
            Error = "Selecciona un proveedor y completa al menos una línea válida.";
            return;
        }

        var serializadaInvalida = Lineas.FirstOrDefault(l =>
        {
            var v = GetVariante(l.ProductoVarianteId);
            return v?.RequiereSerial == true && decimal.Truncate(l.Cantidad) != l.Cantidad;
        });
        if (serializadaInvalida is not null)
        {
            Error = $"La variante '{GetVariante(serializadaInvalida.ProductoVarianteId)?.Sku}' requiere serial/IMEI: la cantidad debe ser un número entero.";
            return;
        }

        Guardando = true;
        var request = new CreateOrdenCompraRequest
        {
            ProveedorId = ProveedorId,
            Observaciones = string.IsNullOrWhiteSpace(Observacion) ? null : [Observacion],
            Detalles = Lineas.Select(l => new CreateDetalleOrdenCompraRequest
            {
                ProductoVarianteId = l.ProductoVarianteId,
                Cantidad = l.Cantidad,
                CostoUnitario = l.CostoUnitario,
                Descuento = l.Descuento,
                Impuesto = l.Impuesto
            }).ToList()
        };
        var result = await Ordenes.Create(request, default);
        Guardando = false;
        if (result.IsSuccess)
            Navigation.NavigateTo($"/inventario/compras/{result.Value.Id}");
        else
            Error = result.Error.Message;
    }

    private sealed class LineaOrdenForm
    {
        public int ProductoVarianteId { get; set; }
        public string? Busqueda { get; set; }
        public decimal Cantidad { get; set; } = 1;
        public decimal CostoUnitario { get; set; }
        public decimal Descuento { get; set; }
        public decimal Impuesto { get; set; }
    }

    private sealed record VarianteOpcion(
        int Id,
        int ProductoBaseId,
        string Nombre,
        string Sku,
        string? Atributos,
        decimal CostoUnitario,
        decimal PrecioVenta,
        bool RequiereSerial,
        bool EsPerecedero,
        string CodigoBase,
        string? CodigoBarras,
        string? CodigoProveedor)
    {
        public string Etiqueta =>
            string.IsNullOrWhiteSpace(Atributos)
                ? $"{Nombre} — {Sku}"
                : $"{Nombre} ({Atributos}) — {Sku}";

        public bool Coincide(string term) =>
            Nombre.ToLowerInvariant().Contains(term) ||
            CodigoBase.ToLowerInvariant().Contains(term) ||
            Sku.ToLowerInvariant().Contains(term) ||
            (Atributos?.ToLowerInvariant().Contains(term) ?? false) ||
            (CodigoBarras?.ToLowerInvariant().Contains(term) ?? false) ||
            (CodigoProveedor?.ToLowerInvariant().Contains(term) ?? false);
    }

    private sealed record ProductoBaseOpcion(
        int Id,
        string Codigo,
        string Nombre,
        decimal PrecioVenta,
        decimal CostoUnitario,
        bool RequiereSerial,
        bool EsPerecedero);

    private sealed class VarianteRapidaForm
    {
        public int ProductoBaseId { get; set; }
        public string Sku { get; set; } = string.Empty;
        public string? Atributos { get; set; }
        public string? CodigoBarras { get; set; }
        public string? CodigoProveedor { get; set; }
        public decimal? PrecioVenta { get; set; }
        public decimal? CostoUnitario { get; set; }
    }

    private sealed class ProductoRapidoForm
    {
        public string Codigo { get; set; } = string.Empty;
        public string Nombre { get; set; } = string.Empty;
        public string Sku { get; set; } = string.Empty;
        public string? Atributos { get; set; }
        public string? CodigoBarras { get; set; }
        public string? CodigoProveedor { get; set; }
        public decimal? PrecioVenta { get; set; }
        public decimal? CostoUnitario { get; set; }
        public bool RequiereSerial { get; set; }
        public bool EsPerecedero { get; set; }
    }
}
