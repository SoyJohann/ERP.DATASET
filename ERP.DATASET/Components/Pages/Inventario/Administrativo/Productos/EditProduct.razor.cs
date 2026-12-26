using ERP.DATA.Services.InventarioService.CategoriaService;
using ERP.DATA.Services.InventarioService.MarcasService;
using ERP.TRAN.CrossLayers.API.Inventario.Categoria.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Categoria.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.Marca.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using Microsoft.AspNetCore.Components;
using ProductoBaseManager = ERP.DATA.Services.InventarioService.BaseProducto.ProductoBaseManager;

namespace ERP.DATASET.Components.Pages.Inventario.Administrativo.Productos;

public partial class EditProduct
{
    [Parameter] public int Id { get; set; }

    [Inject] private ProductoBaseManager ProductoManager { get; set; } = null!;
    [Inject] private CategoriaService CategoriaService { get; set; } = null!;
    [Inject] private MarcasManager MarcasManager { get; set; } = null!;
    [Inject] private NavigationManager NavigationManager { get; set; } = null!;

    private bool _loading = true;
    private bool _saving;
    private bool _notFound;
    private string? _errorMessage;
    private readonly List<string> _errores = new();

    private List<CategoriaDetailDto> _categorias = [];
    private List<MarcasDetailDto> _marcas = [];
    private int _marcaId;

    private ProductoEditDto? _originalProduct;
    private UpdateProductoRequest _request = new();

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading = true;
        _errorMessage = null;
        _notFound = false;

        try
        {
            var categoriasResult = await CategoriaService.List(
                new ListCategoriasRequest { PageNumber = 1, PageSize = 100, OrderBy = "Name" },
                CancellationToken.None);
            _categorias = categoriasResult?.ToList() ?? [];

            var marcasResult = await MarcasManager.List(CancellationToken.None);
            if (marcasResult.IsSuccess)
                _marcas = marcasResult.Value;

            var producto = await ProductoManager.GetProductoForEditAsync(Id, CancellationToken.None);
            if (producto == null)
            {
                _notFound = true;
                return;
            }

            _originalProduct = producto;
            _marcaId = producto.MarcaId ?? 0;

            _request = new UpdateProductoRequest
            {
                Id = producto.Id,
                Codigo = producto.Codigo,
                Nombre = producto.Nombre,
                Descripcion = producto.Descripcion,
                Costo_Unitario = producto.CostoUnitario,
                Precio_Venta = producto.PrecioVenta,
                PorcentajeIVA = producto.PorcentajeIVA,
                PorcentajeICA = producto.PorcentajeICA,
                ImpuestoEspecifico = producto.ImpuestoEspecifico,
                ArancelImportacion = producto.ArancelImportacion,
                ExentoIVA = producto.ExentoIVA,
                GravadoICA = producto.GravadoICA,
                CodigoTributario = producto.CodigoTributario,
                CategoriasIds = producto.Categorias.Select(c => c.Id).ToList(),
                ProveedorId = producto.ProveedorId,
                MarcaId = producto.MarcaId,
                Unidad_Medida = producto.UnidadMedida,
                Peso = producto.Peso,
                Volumen = producto.Volumen,
                Dimensiones = producto.Dimensiones,
                Imagen_Url = producto.ImagenUrl,
                Notas = producto.Notas,
                Tags = producto.Tags,
                RequiereSerial = producto.RequiereSerial,
                EsPerecedero = producto.EsPerecedero,
                Estado = producto.Estado,
                Variantes = producto.Variantes.Select(v => new UpdateProductoVarianteRequest
                {
                    Id = v.Id,
                    CodigoVariante = v.SKU,
                    CodigoBarras = v.CodigoBarras,
                    Atributos = v.Atributos,
                    CodigoProveedor = v.CodigoProveedor,
                    PrecioVenta = v.PrecioVenta,
                    CostoUnitario = v.CostoUnitario,
                    Activo = v.Activo
                }).ToList()
            };

            // Si todas las variantes usan el mismo precio efectivo que la base,
            // dejamos activada la propagación para que actualizar el precio sea directo.
            _request.AplicarPrecioBaseAVariantes =
                producto.Variantes.Count > 0 &&
                producto.Variantes.All(v => (v.PrecioVenta ?? producto.PrecioVenta) == producto.PrecioVenta);
        }
        catch (Exception ex)
        {
            _errorMessage = $"No se pudo cargar el producto: {ex.Message}";
        }
        finally
        {
            _loading = false;
        }
    }

    private void ToggleCategoria(int categoriaId, object? value)
    {
        if (value is bool isChecked)
        {
            if (isChecked)
            {
                if (!_request.CategoriasIds.Contains(categoriaId))
                    _request.CategoriasIds.Add(categoriaId);
            }
            else
            {
                _request.CategoriasIds.Remove(categoriaId);
            }
        }
    }

    private void CopiarPrecioBaseAVariantes()
    {
        foreach (var variante in _request.Variantes)
        {
            variante.PrecioVenta = _request.Precio_Venta;
        }

        _request.AplicarPrecioBaseAVariantes = true;
    }

    private int GetStockVariante(int varianteId)
    {
        return _originalProduct?.Variantes
            .FirstOrDefault(v => v.Id == varianteId)?.Stock ?? 0;
    }

    private bool Validar()
    {
        _errores.Clear();

        if (string.IsNullOrWhiteSpace(_request.Codigo))
            _errores.Add("El código base es obligatorio.");
        else if (_request.Codigo.Trim().Length < 3)
            _errores.Add("El código base debe tener al menos 3 caracteres.");

        if (string.IsNullOrWhiteSpace(_request.Nombre))
            _errores.Add("El nombre del producto es obligatorio.");

        if (_request.Precio_Venta < 0)
            _errores.Add("El precio de venta no puede ser negativo.");

        if (_request.Costo_Unitario < 0)
            _errores.Add("El costo unitario no puede ser negativo.");

        if (_request.PorcentajeIVA is < 0 or > 1)
            _errores.Add("El IVA debe estar entre 0 y 1 (ej: 0.19 para 19%).");

        if (_request.PorcentajeICA is < 0 or > 1)
            _errores.Add("El ICA debe estar entre 0 y 1.");

        foreach (var variante in _request.Variantes)
        {
            if (string.IsNullOrWhiteSpace(variante.CodigoVariante))
                _errores.Add("El SKU de todas las variantes es obligatorio.");

            if (variante.PrecioVenta is < 0)
                _errores.Add($"El precio de venta de la variante '{variante.CodigoVariante}' no puede ser negativo.");

            if (variante.CostoUnitario is < 0)
                _errores.Add($"El costo de la variante '{variante.CodigoVariante}' no puede ser negativo.");
        }

        return _errores.Count == 0;
    }

    private async Task Guardar()
    {
        _errorMessage = null;

        if (!Validar())
            return;

        _saving = true;

        try
        {
            _request.MarcaId = _marcaId > 0 ? _marcaId : null;

            var actualizado = await ProductoManager.UpdateProductoAsync(_request, CancellationToken.None);
            if (!actualizado)
            {
                _errorMessage = "No se encontró el producto que intentas actualizar.";
                return;
            }

            NavigationManager.NavigateTo("/ProductosDashboard");
        }
        catch (Exception ex)
        {
            _errorMessage = ex.Message;
        }
        finally
        {
            _saving = false;
        }
    }

    private static string GetEstadoLabel(ProductoBaseStatus estado) => estado switch
    {
        ProductoBaseStatus.Active => "Activo para venta",
        ProductoBaseStatus.Inactivo => "Inactivo",
        ProductoBaseStatus.Descontinuado => "Descontinuado",
        ProductoBaseStatus.EnDesarrollo => "En desarrollo",
        ProductoBaseStatus.Bloqueado => "Bloqueado",
        _ => estado.ToString()
    };
}
