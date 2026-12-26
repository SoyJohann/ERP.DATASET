using ERP.TRAN.CrossLayers.API.Inventario.OrdenDeCompra.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.Recepcion.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Warehouse.Requests;
using Microsoft.AspNetCore.Components;

namespace ERP.DATASET.Components.Pages.Inventario.Compras;

public partial class RegistrarRecepcion
{
    [Parameter] public int Id { get; set; }
    private OrdenCompraDetailDto? Orden;
    private List<ERP.TRAN.CrossLayers.API.Inventario.Bodega.Responses.WarehouseSummaryDto> ListaBodegas = [];
    private List<LineaRecepcionForm> Lineas = [];
    private int BodegaId;
    private string? Guia, Observaciones, Error;
    private bool Cargando = true, Guardando;

    protected override async Task OnInitializedAsync()
    {
        Orden = await Ordenes.GetById(Id, default);
        ListaBodegas = (await Bodegas.List(new ListWarehousesRequest { PageSize = -1 }, default)).ToList();
        if (Orden is not null)
        {
            Lineas = Orden.Detalles.Select(d => new LineaRecepcionForm(
                d.Id,
                d.ProductoVarianteId,
                d.ProductoNombre ?? "Producto",
                d.SKU ?? "",
                d.Atributos,
                d.RequiereSerial,
                d.EsPerecedero,
                d.Cantidad,
                d.Cantidad)).ToList();
        }
        Cargando = false;
    }

    private async Task Guardar()
    {
        Error = null;
        if (BodegaId <= 0)
        {
            Error = "Selecciona la bodega de recepción.";
            return;
        }

        if (!Lineas.Any(l => l.Recibida > 0) || Lineas.Any(l => l.Recibida < 0 || l.Recibida > l.Esperada))
        {
            Error = "Registra cantidades recibidas válidas (no pueden superar lo pedido).";
            return;
        }

        var activas = Lineas.Where(l => l.Recibida > 0).ToList();
        foreach (var linea in activas)
        {
            if (decimal.Truncate(linea.Recibida) != linea.Recibida)
            {
                Error = $"La cantidad recibida de '{linea.Sku}' debe ser un número entero.";
                return;
            }

            if (linea.RequiereSerial)
            {
                var seriales = linea.Seriales;
                if (seriales.Count != (int)linea.Recibida)
                {
                    Error = $"'{linea.Sku}' requiere serial/IMEI: se recibieron {(int)linea.Recibida} unidades y se capturaron {seriales.Count} seriales.";
                    return;
                }

                if (seriales.Distinct(StringComparer.OrdinalIgnoreCase).Count() != seriales.Count)
                {
                    Error = $"Hay seriales/IMEI repetidos en la línea '{linea.Sku}'.";
                    return;
                }
            }

            if (linea.EsPerecedero && (string.IsNullOrWhiteSpace(linea.Lote) || linea.FechaVencimiento is null))
            {
                Error = $"'{linea.Sku}' es perecedero: registra lote y fecha de vencimiento.";
                return;
            }
        }

        var todosLosSeriales = activas.SelectMany(l => l.Seriales).ToList();
        if (todosLosSeriales.Distinct(StringComparer.OrdinalIgnoreCase).Count() != todosLosSeriales.Count)
        {
            Error = "Hay seriales/IMEI repetidos entre las líneas de la recepción.";
            return;
        }

        Guardando = true;
        var request = new CreateRecepcionRequest
        {
            OrdenCompraId = Id,
            BodegaId = BodegaId,
            GuiaRemisionProveedor = Guia,
            Observaciones = Observaciones,
            Detalles = activas.Select(l => new DetalleRecepcionRequest
            {
                DetalleOrdenCompraId = l.DetalleId,
                ProductoVarianteId = l.ProductoVarianteId,
                CantidadEsperada = l.Esperada,
                CantidadRecibida = l.Recibida,
                ObservacionItem = l.Observacion,
                Seriales = l.Seriales,
                Lote = l.Lote,
                FechaVencimiento = l.FechaVencimiento,
                UbicacionFisica = l.UbicacionFisica
            }).ToList()
        };
        var result = await Recepciones.Crear(request, 1, default);
        Guardando = false;
        if (result.IsSuccess)
            Navigation.NavigateTo($"/inventario/compras/{Id}/calidad");
        else
            Error = result.Error.Message;
    }

    private sealed class LineaRecepcionForm(
        int detalleId,
        int productoVarianteId,
        string nombre,
        string sku,
        string? atributos,
        bool requiereSerial,
        bool esPerecedero,
        decimal esperada,
        decimal recibida)
    {
        public int DetalleId { get; } = detalleId;
        public int ProductoVarianteId { get; } = productoVarianteId;
        public string Nombre { get; } = nombre;
        public string Sku { get; } = sku;
        public string? Atributos { get; } = atributos;
        public bool RequiereSerial { get; } = requiereSerial;
        public bool EsPerecedero { get; } = esPerecedero;
        public decimal Esperada { get; } = esperada;
        public decimal Recibida { get; set; } = recibida;
        public string? Observacion { get; set; }
        public string? SerialesTexto { get; set; }
        public string? Lote { get; set; }
        public DateTime? FechaVencimiento { get; set; }
        public string? UbicacionFisica { get; set; }

        public List<string> Seriales => (SerialesTexto ?? string.Empty)
            .Split(['\n', '\r', ',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();
    }
}
