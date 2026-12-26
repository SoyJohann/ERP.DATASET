using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using ERP.TRAN.CrossLayers.Core.Utilities.Contracts;

namespace ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Requests;

/// <summary>
/// Solicitud de actualización de un producto base y sus variantes.
/// Incluye explícitamente el precio de venta base y, si se desea,
/// la propagación de ese precio a todas las variantes.
/// </summary>
public sealed class UpdateProductoRequest : IValidatableRequest
{
    public int Id { get; set; }

    public string Codigo { get; set; } = null!;
    public string Nombre { get; set; } = null!;
    public string? Descripcion { get; set; }

    public decimal Costo_Unitario { get; set; }
    public decimal Precio_Venta { get; set; }

    public decimal PorcentajeIVA { get; set; }
    public decimal PorcentajeICA { get; set; }
    public decimal ImpuestoEspecifico { get; set; }
    public decimal ArancelImportacion { get; set; }
    public bool ExentoIVA { get; set; }
    public bool GravadoICA { get; set; }
    public string? CodigoTributario { get; set; }

    public List<int> CategoriasIds { get; set; } = new();
    public int? ProveedorId { get; set; }
    public int? MarcaId { get; set; }

    public string Unidad_Medida { get; set; } = "UND";
    public decimal Peso { get; set; }
    public decimal Volumen { get; set; }
    public string? Dimensiones { get; set; }
    public string? Imagen_Url { get; set; }
    public string? Notas { get; set; }
    public string? Tags { get; set; }

    public bool RequiereSerial { get; set; }
    public bool EsPerecedero { get; set; }
    public ProductoBaseStatus Estado { get; set; } = ProductoBaseStatus.Active;

    /// <summary>
    /// Cuando es true, el precio de venta base se copia a todas las variantes.
    /// </summary>
    public bool AplicarPrecioBaseAVariantes { get; set; }

    public List<UpdateProductoVarianteRequest> Variantes { get; set; } = new();

    public bool ParametersAreValid(out string? errors)
    {
        var list = new List<string>();

        if (Id <= 0)
            list.Add("El id del producto es obligatorio.");

        if (string.IsNullOrWhiteSpace(Codigo))
            list.Add("El código es obligatorio.");
        else if (Codigo.Trim().Length < 3)
            list.Add("El código debe tener al menos 3 caracteres.");

        if (string.IsNullOrWhiteSpace(Nombre))
            list.Add("El nombre es obligatorio.");

        if (Precio_Venta < 0)
            list.Add("El precio de venta no puede ser negativo.");

        if (Costo_Unitario < 0)
            list.Add("El costo unitario no puede ser negativo.");

        if (PorcentajeIVA is < 0 or > 1)
            list.Add("El IVA debe estar entre 0 y 1.");

        if (PorcentajeICA is < 0 or > 1)
            list.Add("El ICA debe estar entre 0 y 1.");

        if (Variantes == null)
            list.Add("La lista de variantes no puede ser nula.");

        if (Variantes != null)
        {
            var idsDuplicados = Variantes
                .GroupBy(v => v.Id)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();

            if (idsDuplicados.Any())
                list.Add("Hay variantes duplicadas en la solicitud.");

            foreach (var variante in Variantes)
            {
                if (variante.Id <= 0)
                    list.Add("Todas las variantes deben tener un id válido.");

                if (string.IsNullOrWhiteSpace(variante.CodigoVariante))
                    list.Add("El SKU de cada variante es obligatorio.");

                if (variante.PrecioVenta is < 0)
                    list.Add("El precio de venta de las variantes no puede ser negativo.");

                if (variante.CostoUnitario is < 0)
                    list.Add("El costo unitario de las variantes no puede ser negativo.");
            }
        }

        errors = list.Count > 0 ? string.Join("; ", list) : null;
        return errors == null;
    }
}

public sealed class UpdateProductoVarianteRequest
{
    public int Id { get; set; }
    public string CodigoVariante { get; set; } = null!;
    public string? CodigoBarras { get; set; }
    public string? Atributos { get; set; }
    public string? CodigoProveedor { get; set; }
    public decimal? PrecioVenta { get; set; }
    public decimal? CostoUnitario { get; set; }
    public bool Activo { get; set; } = true;
}
