using ERP.DATA.Services.CajaService;
using ERP.DATA.Services.UserService;
using ERP.TRAN.CrossLayers.API.Pos.Shifts.Requests;
using ERP.TRAN.CrossLayers.API.Pos.Terminals.Responses;
using ERP.TRAN.CrossLayers.API.Users.Enums;
using Microsoft.AspNetCore.Components;

namespace ERP.DATASET.Components.Pages.Caja;

public partial class Dashboard
{
    [Inject] private CajaManager CajaManager { get; set; } = null!;
    [Inject] private UserManager UserManager { get; set; } = null!;
    [Inject] private NavigationManager NavigationManager { get; set; } = null!;

    private bool _isLoading = true;
    private int _currentUserId = 1;
    private UserRole _currentUserRole = UserRole.Cashier;

    private ActiveUserShiftDto? _activeShift;
    private List<PosTerminalDto> _availableTerminals = new();
    private List<ActiveUserShiftDto> _openShifts = new();
    private OpenShiftRequest _request = new();

    private bool _isSubmitting;
    private string? _errorMessage;
    private string? _successMessage;

    // Cierre de Caja Modal
    private bool _showCloseModal;
    private ActiveUserShiftDto? _shiftToClose;
    private bool _hasStaleShift;
    private bool _isClosing;
    private string? _closeModalError;
    private string? _closeModalInfo;
    private CloseShiftRequest _closeRequest = new();

    protected override async Task OnInitializedAsync()
    {
        await LoadCajaStateAsync();
    }

    private async Task LoadCajaStateAsync()
    {
        _isLoading = true;
        _errorMessage = null;

        try
        {
            var userId = await UserManager.GetUserId();
            var role = await UserManager.GetRole();

            _currentUserId = userId ?? 1;
            _currentUserRole = role ?? UserRole.Cashier;

            // 1. Verificar si ya tiene un turno abierto
            _activeShift = await CajaManager.GetActiveShiftForUserAsync(_currentUserId);

            // 1b. Detectar turno sin cerrar del día anterior
            _hasStaleShift = _activeShift != null && _activeShift.OpenedAt.Date < DateTime.UtcNow.Date;

            // 1c. Turnos abiertos en el sistema (incluye los de otros cajeros que
            //     deben cerrarse antes de abrir una caja nueva en esa terminal).
            _openShifts = await CajaManager.ListOpenShiftsAsync();

            // 2. Si no tiene turno abierto, cargar las cajas disponibles
            if (_activeShift == null)
            {
                _availableTerminals = await CajaManager.GetAvailableTerminalsForUserAsync(_currentUserId, _currentUserRole);

                // Si solo hay una terminal libre disponible, preseleccionarla
                var freeTerminals = _availableTerminals.Where(t => !t.HasActiveShift).ToList();
                if (freeTerminals.Count == 1)
                {
                    _request.PosTerminalId = freeTerminals.First().Id;
                }
            }
        }
        catch (Exception ex)
        {
            _errorMessage = $"Error al cargar estado de caja: {ex.Message}";
        }
        finally
        {
            _isLoading = false;
        }

        // Auto-abrir modal de cierre si hay turno sin cerrar del día anterior
        if (_hasStaleShift && _activeShift != null)
        {
            OpenCloseShiftModal();
        }
    }

    private async Task HandleOpenShift()
    {
        _errorMessage = null;

        if (_request.PosTerminalId <= 0)
        {
            _errorMessage = "Debe seleccionar una terminal POS válida para abrir el turno.";
            return;
        }

        if (_request.InitialCash < 0)
        {
            _errorMessage = "La base inicial de efectivo no puede ser un valor negativo.";
            return;
        }

        try
        {
            _isSubmitting = true;

            await CajaManager.OpenShiftAsync(_request, _currentUserId, default);

            // Redirigir a la pantalla de ventas
            NavigationManager.NavigateTo("/ventas/nueva");
        }
        catch (PendingShiftClosureException ex)
        {
            if (ex.IsOwnShift)
            {
                // El turno pendiente es del propio cajero: se le lleva directo al arqueo.
                await RedirectToClosePendingShiftAsync(ex);
            }
            else
            {
                // Turno de otro cajero: la alerta es informativa y cerrarlo es opcional.
                // El usuario puede abrir otra caja disponible sin cerrar la ajena.
                await LoadCajaStateAsync();
                _errorMessage = ex.Message +
                    " Puede cerrarlo ahora si lo desea (opcional) o abrir otra caja disponible.";
            }
        }
        catch (Exception ex)
        {
            _errorMessage = ex.Message;
        }
        finally
        {
            _isSubmitting = false;
        }
    }

    /// <summary>
    /// Abre el modal de cierre para el turno pendiente del propio cajero.
    /// Para turnos de otros cajeros solo se muestra la alerta y el cierre queda opcional.
    /// </summary>
    private async Task RedirectToClosePendingShiftAsync(PendingShiftClosureException ex)
    {
        var turno = await CajaManager.GetOpenShiftByIdAsync(ex.PendingShiftId);

        if (turno == null)
        {
            // Otro proceso lo cerró mientras tanto: recargar y dejar abrir.
            _successMessage = "El turno anterior acaba de cerrarse. Ya puede abrir una caja nueva.";
            await LoadCajaStateAsync();
            return;
        }

        ShowCloseModalFor(turno, ex.Message);
    }

    private void OpenCloseShiftModal()
    {
        if (_activeShift == null) return;
        ShowCloseModalFor(_activeShift, null);
    }

    private void ShowCloseModalFor(ActiveUserShiftDto shift, string? info)
    {
        _shiftToClose = shift;
        _closeRequest = new CloseShiftRequest
        {
            PosShiftId = shift.ShiftId,
            ActualCash = 0,
            Notes = null
        };
        _closeModalError = null;
        _closeModalInfo = info;
        _showCloseModal = true;
    }

    /// <summary>Botón "Cerrar turno anterior" de la lista de turnos abiertos.</summary>
    private async Task ClosePendingShift(int shiftId)
    {
        var turno = await CajaManager.GetOpenShiftByIdAsync(shiftId);
        if (turno == null)
        {
            _successMessage = "Ese turno ya fue cerrado por otro usuario.";
            await LoadCajaStateAsync();
            return;
        }

        ShowCloseModalFor(turno,
            $"Turno #{turno.ShiftId} en '{turno.TerminalName}' de la sucursal " +
            $"{turno.StoreName}, abierto el {turno.OpenedAt.ToLocalTime():dd/MM/yyyy HH:mm}. " +
            "Debe cerrarlo antes de abrir una caja nueva.");
    }

    private void CloseCloseShiftModal()
    {
        _showCloseModal = false;
        _shiftToClose = null;
        _closeModalInfo = null;
    }

    private async Task ExecuteCloseShift()
    {
        _closeModalError = null;

        if (_shiftToClose == null)
        {
            _closeModalError = "No hay un turno seleccionado para cerrar.";
            return;
        }

        if (_closeRequest.ActualCash < 0)
        {
            _closeModalError = "El efectivo real contado no puede ser negativo.";
            return;
        }

        try
        {
            _isClosing = true;

            _closeRequest.PosShiftId = _shiftToClose.ShiftId;

            var resultado = await CajaManager.CierreCaja(_closeRequest, _currentUserId, default);

            _showCloseModal = false;
            _shiftToClose = null;
            _closeModalInfo = null;
            _successMessage = $"Turno #{resultado.Id} cerrado exitosamente. Efectivo esperado: {resultado.TotalExpectedCash:C0}, Contado: {resultado.ActualCash:C0}, Diferencia: {resultado.Difference:C0}";

            // Recargar estado
            await LoadCajaStateAsync();
        }
        catch (Exception ex)
        {
            _closeModalError = ex.Message;
        }
        finally
        {
            _isClosing = false;
        }
    }
}
