using ERP.TRAN.CrossLayers.API.Inventario.ControlCalidad.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.OrdenDeCompra.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.Recepcion.Responses;
using Microsoft.AspNetCore.Components;

namespace ERP.DATASET.Components.Pages.Inventario.Compras;

public partial class ControlCalidad
{
    [Parameter] public int Id { get; set; }
    private OrdenCompraDetailDto? Orden;
    private RecepcionDetailDto? Recepcion;
    private readonly List<LineaCalidadForm> Lineas = [];
    private string? Observaciones, Error;
    private bool Cargando = true, Guardando, YaExiste;

    protected override async Task OnInitializedAsync()
    {
        Orden = await Ordenes.GetById(Id, default);
        if (Orden?.RecepcionId is int recepcionId)
            Recepcion = await Recepciones.GetById(recepcionId, default);
        YaExiste = Orden?.QualityReviewId is not null;
        if (Orden is not null && Recepcion is not null && !YaExiste)
        {
            Lineas.AddRange(Recepcion.Detalles
                .Where(r => r.CantidadRecibida > 0)
                .Select(r =>
                {
                    var ordenDetalle = Orden.Detalles.FirstOrDefault(d => d.Id == r.DetalleOrdenCompraId)
                        ?? Orden.Detalles.FirstOrDefault(d => d.ProductoVarianteId == r.ProductoVarianteId);
                    var detalleId = r.DetalleOrdenCompraId > 0 ? r.DetalleOrdenCompraId : ordenDetalle?.Id ?? 0;
                    var requiereSerial = r.RequiereSerial || ordenDetalle?.RequiereSerial == true;
                    var unidades = (r.Unidades ?? [])
                        .Select(u => new UnidadCalidadForm(u.Id, u.SerialNumber, u.Lote, u.UbicacionFisica))
                        .ToList();
                    return new LineaCalidadForm(
                        detalleId,
                        r.ProductoVarianteId,
                        r.ProductoNombre ?? ordenDetalle?.ProductoNombre ?? "Producto",
                        r.SKU ?? ordenDetalle?.SKU ?? "",
                        r.Atributos ?? ordenDetalle?.Atributos,
                        r.CantidadRecibida,
                        requiereSerial,
                        unidades);
                }));
        }
        Cargando = false;
    }

    private static void SetDecision(UnidadCalidadForm unidad, bool aprobada)
    {
        unidad.Aprobada = aprobada;
        if (aprobada) unidad.Motivo = null;
    }

    private static void AjustarDesdeAprobada(LineaCalidadForm linea)
    {
        if (linea.Aprobada < 0) linea.Aprobada = 0;
        if (linea.Aprobada > linea.Recibida) linea.Aprobada = linea.Recibida;
        linea.Rechazada = linea.Recibida - linea.Aprobada;
    }

    private static void AjustarDesdeRechazada(LineaCalidadForm linea)
    {
        if (linea.Rechazada < 0) linea.Rechazada = 0;
        if (linea.Rechazada > linea.Recibida) linea.Rechazada = linea.Recibida;
        linea.Aprobada = linea.Recibida - linea.Rechazada;
    }

    private async Task Guardar()
    {
        Error = null;
        if (Recepcion is null || Lineas.Count == 0 || Lineas.Any(l => l.DetalleOrdenCompraId <= 0))
        {
            Error = "No se pudieron asociar las líneas recibidas con la orden de compra.";
            return;
        }

        foreach (var linea in Lineas)
        {
            if (linea.RequiereSerial)
            {
                if (linea.Unidades.Count != (int)linea.Recibida)
                {
                    Error = $"La línea '{linea.Sku}' requiere revisar cada serial recibido ({linea.Unidades.Count} de {(int)linea.Recibida}).";
                    return;
                }

                if (linea.Unidades.Any(u => !u.Aprobada && string.IsNullOrWhiteSpace(u.Motivo)))
                {
                    Error = $"Indica el motivo de rechazo de cada serial rechazado en '{linea.Sku}'.";
                    return;
                }
            }
            else
            {
                if (linea.Aprobada < 0 || linea.Rechazada < 0 || linea.Aprobada + linea.Rechazada != linea.Recibida)
                {
                    Error = $"La línea '{linea.Sku}' debe distribuir exactamente lo recibido entre aprobado y rechazado.";
                    return;
                }

                if (linea.Rechazada > 0 && string.IsNullOrWhiteSpace(linea.Motivo))
                {
                    Error = $"Indica el motivo de rechazo de la línea '{linea.Sku}'.";
                    return;
                }
            }
        }

        Guardando = true;
        var request = new CreateQualityReviewRequest
        {
            OrdenCompraId = Id,
            RecepcionId = Recepcion.Id,
            ObservacionesGenerales = Observaciones,
            Items = Lineas.Select(l =>
            {
                if (l.RequiereSerial)
                {
                    var rechazadas = l.Unidades.Where(u => !u.Aprobada).ToList();
                    var motivo = rechazadas.Count > 0
                        ? string.Join("; ", rechazadas.Select(u => $"{u.SerialNumber}: {u.Motivo!.Trim()}"))
                        : null;
                    return new QualityReviewItemRequest
                    {
                        DetalleOrdenCompraId = l.DetalleOrdenCompraId,
                        ProductoVarianteId = l.ProductoVarianteId,
                        CantidadRecibida = l.Recibida,
                        CantidadAprobada = l.Unidades.Count(u => u.Aprobada),
                        CantidadRechazada = rechazadas.Count,
                        MotivoRechazo = motivo,
                        Unidades = l.Unidades.Select(u => new QualityReviewUnitRequest
                        {
                            UnidadRecepcionCompraId = u.UnidadRecepcionCompraId,
                            Aprobada = u.Aprobada,
                            MotivoRechazo = u.Aprobada ? null : u.Motivo?.Trim()
                        }).ToList()
                    };
                }

                return new QualityReviewItemRequest
                {
                    DetalleOrdenCompraId = l.DetalleOrdenCompraId,
                    ProductoVarianteId = l.ProductoVarianteId,
                    CantidadRecibida = l.Recibida,
                    CantidadAprobada = l.Aprobada,
                    CantidadRechazada = l.Rechazada,
                    MotivoRechazo = l.Motivo
                };
            }).ToList()
        };
        var result = await Calidad.Create(request, default);
        Guardando = false;
        if (result.IsSuccess)
            Navigation.NavigateTo($"/inventario/compras/{Id}");
        else
            Error = result.Error.Message;
    }

    private sealed class LineaCalidadForm(
        int detalleOrdenCompraId,
        int productoVarianteId,
        string nombre,
        string sku,
        string? atributos,
        decimal recibida,
        bool requiereSerial,
        List<UnidadCalidadForm> unidades)
    {
        public int DetalleOrdenCompraId { get; } = detalleOrdenCompraId;
        public int ProductoVarianteId { get; } = productoVarianteId;
        public string Nombre { get; } = nombre;
        public string Sku { get; } = sku;
        public string? Atributos { get; } = atributos;
        public decimal Recibida { get; } = recibida;
        public bool RequiereSerial { get; } = requiereSerial;
        public List<UnidadCalidadForm> Unidades { get; } = unidades;
        public decimal Aprobada { get; set; } = recibida;
        public decimal Rechazada { get; set; }
        public string? Motivo { get; set; }
        public int AprobadasMostradas => RequiereSerial ? Unidades.Count(u => u.Aprobada) : (int)Aprobada;
        public int RechazadasMostradas => RequiereSerial ? Unidades.Count(u => !u.Aprobada) : (int)Rechazada;
    }

    private sealed class UnidadCalidadForm(int id, string serialNumber, string? lote, string? ubicacionFisica)
    {
        public int UnidadRecepcionCompraId { get; } = id;
        public string SerialNumber { get; } = serialNumber;
        public string? Lote { get; } = lote;
        public string? UbicacionFisica { get; } = ubicacionFisica;
        public bool Aprobada { get; set; } = true;
        public string? Motivo { get; set; }
    }
}
