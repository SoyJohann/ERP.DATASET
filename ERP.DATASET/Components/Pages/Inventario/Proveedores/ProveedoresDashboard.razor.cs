using ERP.DATA.Services.Inventario.ProveedorService;
using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Proveedor.Responses;
using Microsoft.AspNetCore.Components;

namespace ERP.DATASET.Components.Pages.Inventario.Proveedores;

public partial class ProveedoresDashboard
{
    [Inject] private SupplierService SupplierService { get; set; } = null!;

    private bool _loading = true;
    private string? _error;
    private string? _success;
    private List<ProveedorSummaryDto> _items = new();
    private int _total;

    private string _search = string.Empty;
    private string _statusFilter = string.Empty;

    private bool _showFormModal;
    private bool _saving;
    private int? _editingId;
    private string? _formError;
    private ProveedorForm _form = new();

    private ProveedorSummaryDto? _itemToDelete;
    private bool _deleting;

    protected override async Task OnInitializedAsync()
    {
        _error = null;
        await CargarAsync();
    }

    private async Task CargarAsync()
    {
        _loading = true;
        try
        {
            bool? activo = _statusFilter switch
            {
                "activos" => true,
                "inactivos" => false,
                _ => null
            };

            var request = new ListProveedorRequest(
                pageNumber: 1,
                pageSize: -1,
                search: string.IsNullOrWhiteSpace(_search) ? null : _search.Trim(),
                activo: activo);

            var result = await SupplierService.ListAsync(request, CancellationToken.None);
            _items = result.ToList();
            _total = result.TotalCount;
        }
        catch (Exception ex)
        {
            _items = new List<ProveedorSummaryDto>();
            _total = 0;
            _error = $"No se pudieron cargar los proveedores: {ex.Message}";
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task OnSearchInput(ChangeEventArgs e)
    {
        _search = e.Value?.ToString() ?? string.Empty;
        _error = null;
        await CargarAsync();
    }

    private async Task OnStatusFilterChanged(ChangeEventArgs e)
    {
        _statusFilter = e.Value?.ToString() ?? string.Empty;
        _error = null;
        await CargarAsync();
    }

    private async Task LimpiarFiltros()
    {
        _search = string.Empty;
        _statusFilter = string.Empty;
        _error = null;
        await CargarAsync();
    }

    private void AbrirNuevo()
    {
        _error = null;
        _success = null;
        _editingId = null;
        _form = new ProveedorForm();
        _formError = null;
        _showFormModal = true;
    }

    private async Task AbrirEdicionAsync(ProveedorSummaryDto proveedor)
    {
        _error = null;
        _success = null;

        try
        {
            var detalle = await SupplierService.GetProveedorById(
                new GetProveedorByIdRequest { Id = proveedor.Id },
                CancellationToken.None);

            if (detalle == null)
            {
                _error = "No se encontró el proveedor seleccionado.";
                return;
            }

            _editingId = proveedor.Id;
            _form = new ProveedorForm
            {
                Nombre = detalle.Nombre,
                Nit = detalle.Nit,
                Direccion = detalle.Direccion,
                Telefono = detalle.Telefono,
                Email = detalle.Email,
                Activo = detalle.Activo
            };
            _formError = null;
            _showFormModal = true;
        }
        catch (Exception ex)
        {
            _error = $"No se pudo cargar el proveedor: {ex.Message}";
        }
    }

    private void CerrarFormulario()
    {
        if (_saving)
            return;

        _showFormModal = false;
        _formError = null;
    }

    private async Task GuardarAsync()
    {
        if (_saving)
            return;

        _formError = null;
        _saving = true;

        try
        {
            if (_editingId is int id)
            {
                var request = new UpdateProveedorRequest
                {
                    Id = id,
                    Nombre = _form.Nombre,
                    Nit = _form.Nit,
                    Direccion = _form.Direccion,
                    Telefono = _form.Telefono,
                    Email = _form.Email,
                    Activo = _form.Activo
                };

                var actualizado = await SupplierService.UpdateProveedor(request, CancellationToken.None);
                if (actualizado == null)
                {
                    _formError = "El proveedor ya no existe o no se pudo actualizar.";
                    return;
                }

                _success = $"Proveedor '{actualizado.Nombre}' actualizado correctamente.";
            }
            else
            {
                var request = new CreateProveedorRequest
                {
                    Nombre = _form.Nombre,
                    Nit = _form.Nit,
                    Direccion = _form.Direccion,
                    Telefono = _form.Telefono,
                    Email = _form.Email,
                    Activo = _form.Activo
                };

                var creado = await SupplierService.AddProveedorAsync(request, CancellationToken.None);
                _success = $"Proveedor '{creado.Nombre}' creado correctamente.";
            }

            _showFormModal = false;
            await CargarAsync();
        }
        catch (Exception ex)
        {
            _formError = ex.Message;
        }
        finally
        {
            _saving = false;
        }
    }

    private void ConfirmarEliminar(ProveedorSummaryDto proveedor)
    {
        _error = null;
        _success = null;
        _itemToDelete = proveedor;
    }

    private void CerrarConfirmacion()
    {
        if (_deleting)
            return;

        _itemToDelete = null;
    }

    private async Task EliminarConfirmadoAsync()
    {
        if (_itemToDelete == null || _deleting)
            return;

        var proveedor = _itemToDelete;
        _deleting = true;
        _error = null;
        _success = null;

        try
        {
            var eliminado = await SupplierService.DeleteProveedorById(
                new DeleteProveedorByIdRequest { Id = proveedor.Id },
                CancellationToken.None);

            if (eliminado)
            {
                _success = $"Proveedor '{proveedor.Nombre}' eliminado correctamente.";
            }
            else
            {
                _error = "El proveedor ya no existe o no se pudo eliminar.";
            }
        }
        catch (Exception)
        {
            _error = "No se puede eliminar este proveedor porque tiene productos u órdenes de compra asociadas. " +
                     "Puedes editarlo y marcarlo como inactivo.";
        }
        finally
        {
            _deleting = false;
            _itemToDelete = null;
            await CargarAsync();
        }
    }

    private sealed class ProveedorForm
    {
        public string Nombre { get; set; } = string.Empty;
        public string? Nit { get; set; }
        public string? Direccion { get; set; }
        public string? Telefono { get; set; }
        public string? Email { get; set; }
        public bool Activo { get; set; } = true;
    }
}
