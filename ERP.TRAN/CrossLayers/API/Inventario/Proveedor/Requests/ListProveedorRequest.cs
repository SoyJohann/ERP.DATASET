using Ardalis.GuardClauses;
using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Responses;
using ERP.TRAN.CrossLayers.Core.Utilities.Base.Requests;
using ERP.TRAN.CrossLayers.Core.Utilities.Contracts;
using System.ComponentModel;

namespace ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Requests;

public sealed class ListProveedorRequest : BaseListRequest, IValidatableRequest
{
    public ListProveedorRequest()
    {
        OrderBy = $"{nameof(ProveedorDetailDto.Nombre)} asc";
    }

    /// <summary>
    /// Crea una solicitud para listar proveedores.
    /// </summary>
    /// <param name="pageNumber">Número de página (comienza en 1)</param>
    /// <param name="pageSize">Tamaño de página; -1 no impone límites</param>
    /// <param name="minDate">Fecha mínima de creación</param>
    /// <param name="maxDate">Fecha máxima de creación</param>
    /// <param name="orderBy">Criterio de ordenamiento</param>
    /// <param name="search">Texto a buscar en nombre, NIT, dirección, teléfono o correo</param>
    /// <param name="activo">Filtro por estado activo/inactivo</param>
    public ListProveedorRequest(
        int pageNumber,
        int pageSize,
        DateTime? minDate = null,
        DateTime? maxDate = null,
        string? orderBy = null,
        string? search = null,
        bool? activo = null)
    {
        OrderBy = orderBy ?? OrderBy;
        PageNumber = Guard.Against.Expression(i => i < 1, pageNumber, "Inválido");
        PageSize = pageSize;
        MinDate = minDate;
        MaxDate = maxDate;
        Search = search;
        Activo = activo;
    }

    /// <summary>
    /// Fecha mínima de creación (opcional).
    /// </summary>
    [DisplayName("Filtro: Mínima fecha de creación")]
    public DateTime? MinDate { get; set; }

    /// <summary>
    /// Fecha máxima de creación (opcional).
    /// </summary>
    [DisplayName("Filtro: Máxima fecha de creación")]
    public DateTime? MaxDate { get; set; }

    /// <summary>
    /// Texto de búsqueda sobre nombre, NIT, dirección, teléfono o correo.
    /// </summary>
    public string? Search { get; set; }

    /// <summary>
    /// Filtro por estado activo/inactivo.
    /// </summary>
    public bool? Activo { get; set; }

    public override bool ParametersAreValid(out string? errors)
    {
        var errorList = new List<string>();

        if (PageNumber < 1)
            errorList.Add("El número de página debe ser mayor o igual a 1.");

        if (PageSize == 0)
            errorList.Add("El tamaño de página no puede ser 0. Usa -1 si deseas obtener todos los registros sin límite.");

        if (MinDate.HasValue && MaxDate.HasValue && MinDate > MaxDate)
            errorList.Add("La fecha mínima no puede ser mayor que la fecha máxima.");

        if (!string.IsNullOrWhiteSpace(OrderBy))
        {
            var validFields = new[]
            {
                nameof(ProveedorDetailDto.Id),
                nameof(ProveedorDetailDto.Nombre),
                nameof(ProveedorDetailDto.Nit),
                nameof(ProveedorDetailDto.Activo),
                nameof(ProveedorDetailDto.FechaCreacion),
                nameof(ProveedorDetailDto.FechaActualizacion)
            };

            if (!validFields.Any(v => OrderBy.Contains(v, StringComparison.OrdinalIgnoreCase)))
            {
                errorList.Add($"El campo de ordenamiento '{OrderBy}' no es válido. Campos permitidos: {string.Join(", ", validFields)}.");
            }
        }

        errors = errorList.Count > 0 ? string.Join("; ", errorList) : null;
        return string.IsNullOrEmpty(errors);
    }
}
