using ERP.DATA.Services.InventarioService.CategoriaService;
using ERP.TRAN.CrossLayers.API.Inventario.Categoria.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Categoria.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoBase.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ProductoBaseManager = ERP.DATA.Services.InventarioService.BaseProducto.ProductoBaseManager;

namespace ERP.DATASET.Components.Pages.Inventario.Administrativo.Productos;

public partial class ProductosDashboard
{
    [Inject] private NavigationManager NavigationManager { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;
    private string _searchText = string.Empty;
    private string _selectedCategory = string.Empty;
    private string _stockFilter = string.Empty;
    private string _productStatusFilter = string.Empty;

    private int _currentPage = 1;
    private const int PageSize = 15;

    private int _totalItems;
    private int _totalPages;

    private bool _isLoading = false;
    private string? _errorMessage;
    private string? _successMessage;

    private List<ProductoSummaryDto> _productos = new();
    private List<CategoriaDetailDto> _categorias = [];

    private bool _showDetailModal;
    private ProductoEditDto? _detailProduct;
    private string _detalleTabActiva = "producto";
    private bool _codigoCopiado;
    private ProductoSummaryDto? _productToDelete;
    private bool _deleting;

    [Inject] public ProductoBaseManager ProductoManager { get; set; } = null!;

    [Inject] public CategoriaService CategoriaService { get; set; } = null!;

    protected override async Task OnInitializedAsync()
    {
        await GetCategorias();
        await GetProductos();
    }

    private async Task GetCategorias()
    {
        try
        {
            var request = new ListCategoriasRequest(
                1, 100, minDate: null, maxDate: null
            );

            var result = await CategoriaService.List(request, CancellationToken.None);
            if (result.Count > 0)
            {
                _categorias = result.ToList();
            }
        }
        catch (Exception ex)
        {
            _errorMessage = $"No se pudieron cargar las categorías: {ex.Message}";
        }
    }

    private async Task GetProductos()
    {
        _isLoading = true;

        try
        {
            var request = new ListProductRequest(
                pageNumber: _currentPage,
                pageSize: PageSize,
                minDate: null,
                maxDate: null,
                orderBy: null
            )
            {
                StatusFilter = string.IsNullOrWhiteSpace(_productStatusFilter) ? null : _productStatusFilter
            };

            var result = await ProductoManager.ListAsync(
                request,
                searchTerm: _searchText,
                categoryName: _selectedCategory,
                stockFilter: _stockFilter,
                CancellationToken.None
            );

            _productos = result.ToList();
            _totalItems = result.TotalCount;
            _totalPages = result.TotalPages;
        }
        catch (Exception ex)
        {
            _productos = new List<ProductoSummaryDto>();
            _totalItems = 0;
            _totalPages = 0;
            _errorMessage = $"No se pudieron cargar los productos: {ex.Message}";
        }
        finally
        {
            _isLoading = false;
        }
    }

    // Controladores de eventos de filtros
    private async Task OnSearchInput(ChangeEventArgs e)
    {
        _searchText = e.Value?.ToString() ?? string.Empty;
        _currentPage = 1;
        await GetProductos();
    }

    private async Task OnCategoryChanged(ChangeEventArgs e)
    {
        _selectedCategory = e.Value?.ToString() ?? string.Empty;
        _currentPage = 1;
        await GetProductos();
    }

    private async Task OnStockFilterChanged(ChangeEventArgs e)
    {
        _stockFilter = e.Value?.ToString() ?? string.Empty;
        _currentPage = 1;
        await GetProductos();
    }

    private async Task OnProductStatusFilterChanged(ChangeEventArgs e)
    {
        _productStatusFilter = e.Value?.ToString() ?? string.Empty;
        _currentPage = 1;
        await GetProductos();
    }

    private async Task ChangePage(int page)
    {
        if (page < 1 || page > _totalPages || page == _currentPage)
            return;

        _currentPage = page;
        await GetProductos();
    }

    private int TotalPages => _totalPages;

    private async Task ClearFilters()
    {
        _searchText = string.Empty;
        _selectedCategory = string.Empty;
        _stockFilter = string.Empty;
        _productStatusFilter = string.Empty;
        _currentPage = 1;

        await GetProductos();
    }

    private async Task Ver(ProductoSummaryDto producto)
    {
        _errorMessage = null;

        if (producto.Id is not > 0)
            return;

        try
        {
            _detailProduct = await ProductoManager.GetProductoForEditAsync(producto.Id.Value, CancellationToken.None);

            if (_detailProduct == null)
            {
                _errorMessage = "No se encontró el producto seleccionado.";
                return;
            }

            _detalleTabActiva = "producto";
            _codigoCopiado = false;
            _showDetailModal = true;
        }
        catch (Exception ex)
        {
            _errorMessage = $"No se pudo cargar el detalle del producto: {ex.Message}";
        }
    }

    private void CerrarDetalle()
    {
        _showDetailModal = false;
        _detailProduct = null;
        _codigoCopiado = false;
    }

    private void SeleccionarTabDetalle(string tab)
    {
        _detalleTabActiva = tab;
    }

    private async Task CopiarCodigoAsync()
    {
        if (_detailProduct == null || string.IsNullOrWhiteSpace(_detailProduct.Codigo))
            return;

        try
        {
            await JS.InvokeVoidAsync("navigator.clipboard.writeText", _detailProduct.Codigo);
            _codigoCopiado = true;
        }
        catch (JSException)
        {
            _codigoCopiado = false;
        }
    }

    private static string ConstruirMetaProducto(ProductoEditDto producto)
    {
        var partes = new List<string>
        {
            $"Unidad de medida: {producto.UnidadMedida}",
            $"{producto.Variantes.Count} {(producto.Variantes.Count == 1 ? "variante" : "variantes")}",
            producto.RequiereSerial ? "Requiere serial / IMEI" : "No requiere serial"
        };

        return string.Join(" · ", partes);
    }

    private void Editar(ProductoSummaryDto producto)
    {
        if (producto.Id is not > 0)
            return;

        NavigationManager.NavigateTo($"/inventario/productos/editar/{producto.Id.Value}");
    }

    private void EditarDesdeDetalle(ProductoEditDto producto)
    {
        CerrarDetalle();
        NavigationManager.NavigateTo($"/inventario/productos/editar/{producto.Id}");
    }

    private void ConfirmarEliminar(ProductoSummaryDto producto)
    {
        _errorMessage = null;
        _productToDelete = producto;
    }

    private void CerrarConfirmacion()
    {
        if (_deleting)
            return;

        _productToDelete = null;
    }

    private async Task EliminarConfirmado()
    {
        if (_productToDelete?.Id is not > 0)
            return;

        _deleting = true;
        _errorMessage = null;
        _successMessage = null;

        try
        {
            var eliminado = await ProductoManager.DeleteProductoById(_productToDelete.Id.Value, CancellationToken.None);
            if (eliminado)
            {
                _successMessage = $"Producto '{_productToDelete.Nombre}' eliminado correctamente.";
            }
            else
            {
                _errorMessage = "El producto ya no existe o no se pudo eliminar.";
            }
        }
        catch (Exception)
        {
            _errorMessage = "No se puede eliminar este producto porque tiene ventas, movimientos, unidades o variantes asociadas. " +
                            "Puedes editarlo y cambiar su estado a Inactivo o Descontinuado.";
        }
        finally
        {
            _deleting = false;
            _productToDelete = null;
            await GetProductos();
        }
    }

    private void NuevoProducto()
    {
        NavigationManager.NavigateTo("/inventario/productos/nuevo");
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

    private static string GetEstadoCss(ProductoBaseStatus estado) => estado switch
    {
        ProductoBaseStatus.Active => "success",
        ProductoBaseStatus.Inactivo => "inactive",
        ProductoBaseStatus.Descontinuado => "warning",
        ProductoBaseStatus.EnDesarrollo => "info",
        ProductoBaseStatus.Bloqueado => "danger",
        _ => "inactive"
    };

    private static string GetEstadoBadgeClasses(ProductoBaseStatus estado) => estado switch
    {
        ProductoBaseStatus.Active => "border-emerald-200 bg-emerald-50 text-emerald-700",
        ProductoBaseStatus.Descontinuado => "border-amber-200 bg-amber-50 text-amber-800",
        ProductoBaseStatus.EnDesarrollo => "border-sky-200 bg-sky-50 text-sky-800",
        ProductoBaseStatus.Bloqueado => "border-rose-200 bg-rose-50 text-rose-800",
        _ => "border-slate-200 bg-slate-50 text-slate-600"
    };
}
