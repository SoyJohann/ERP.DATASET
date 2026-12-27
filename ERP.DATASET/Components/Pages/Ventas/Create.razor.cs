using System.Security.Claims;
using System.Text.Json;
using ERP.DATA.Services.InventarioService.CategoriaService;
using ERP.DATA.Services.VentasService.ClientService;
using ERP.DATA.Services.VentasService.SaleService;
using ERP.TRAN.CrossLayers.API.Inventario.Categoria.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.Categoria.Responses;
using ERP.TRAN.CrossLayers.API.Inventario.Bodega.Responses;
using ERP.TRAN.CrossLayers.API.Pos.Clients.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Clients.Requests;
using ERP.TRAN.CrossLayers.API.Pos.Clients.Responses;
using ERP.TRAN.CrossLayers.API.Pos.Payments.Enums;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Requests;
using ERP.TRAN.CrossLayers.API.Pos.Sales.Responses;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using ERP.DATA.Services.CajaService;
using Microsoft.JSInterop;
using ERP.DATA.Services.UserService;
using ERP.TRAN.CrossLayers.API.Pos.Terminals.Responses;

namespace ERP.DATASET.Components.Pages.Ventas;

public partial class Create
{
    [Inject] private CajaManager CajaManager { get; set; } = null!;
    [Inject] private UserManager UserManager { get; set; } = null!;
    private ActiveUserShiftDto? _turnoActivo;
    [Inject] private ClientService ClientService { get; set; } = null!;

    [Inject] private SaleService _saleService { get; set; } = null!;
    [Inject] private CategoriaService CategoriaService { get; set; } = null!;
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;

    private List<ClientSummaryDto> _clientes = [];
    private List<WarehouseSummaryDto> _bodegas = [];
    private List<CategoriaDetailDto> _categorias = [];
    private List<BarcodeLookupResultDto> _catalogProducts = [];
    private readonly List<PosCartLineForm> _cart = [];

    private int _clientId;
    private int _warehouseId;
    private string? _notes;

    // Pistola de códigos de barras
    private string? _barcodeInput;


    // Resultados de búsqueda unificada
    private List<BarcodeLookupResultDto> _searchResults = new();
    private bool _showSearchResults = false;
    private bool _searchPerformed = false;
    private int _selectedSearchResultIndex = -1;
    private CancellationTokenSource? _searchCts;

    private bool _soundEnabled = true;
    private bool _loading = true;
    private bool _saving;
    private string? _error;
    private string? _scanSuccessMessage;

    // Métodos de pago y caja
    private decimal _paymentAmount;
    private PaymentMethod _paymentMethod = PaymentMethod.Cash;
    private int _currentUserId;
    private string _currentUserName = "Cajero";

    // Filtros de catálogo visual
    private bool _showCatalogGrid = false;
    private int _selectedCategory = 0;

    // Modales
    private bool _showClientModal = false;
    private string _clientSearchText = "";
    private string _newClientName = "";
    private DniType _newClientDniType = DniType.cc;
    private string _newClientDoc = "";
    private string _newClientEmail = "";
    private string _newClientPhone = "";

    private bool _showReceiptModal = false;
    private SaleDetailDto? _completedSale;

    // Captura de serial para productos serializados agregados sin serial (catálogo/SKU/nombre)
    private bool _showSerialModal = false;
    private BarcodeLookupResultDto? _pendingSerialProduct;
    private string? _serialCaptureInput;
    private string? _serialCaptureError;
    private bool _validatingSerial = false;

    private ClientSummaryDto? SelectedClient => _clientes.FirstOrDefault(c => c.Id == _clientId);

    private IEnumerable<BarcodeLookupResultDto> FilteredCatalog =>
        _selectedCategory == 0
            ? _catalogProducts
            : _catalogProducts.Where(p => p.Categorias != null && p.Categorias.Any(c => c.Id == _selectedCategory));

    private IEnumerable<ClientSummaryDto> FilteredClients
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_clientSearchText))
                return _clientes;
            var s = _clientSearchText.Trim().ToLower();
            return _clientes.Where(c => c.Name.ToLower().Contains(s) || c.IdentificationNumber.ToLower().Contains(s));
        }
    }

    private decimal CartSubtotal => _cart.Sum(l => l.Subtotal);
    private decimal CartTax => _cart.Sum(l => l.TaxAmount);
    private decimal CartTotal => _cart.Sum(l => l.LineTotal);

    protected override async Task OnInitializedAsync()
    {
        await LoadInitialData();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await FocusBarcodeInput();
        }
    }

    private async Task LoadInitialData()
    {
        _loading = true;
        try
        {
            // Obtener usuario actual
            var userId = await UserManager.GetUserId();
            _currentUserId = userId ?? 0;
            if (_currentUserId <= 0)
            {
                _error = "No se pudo identificar el usuario autenticado.";
                return;
            }
            _currentUserName = (await UserManager.GetClaims(ClaimTypes.Name)).FirstOrDefault()?.Value ?? "Cajero";

            // Obtener turno activo
            _turnoActivo = await CajaManager.GetActiveShiftForUserAsync(_currentUserId, default);
            if (_turnoActivo == null)
            {
                _error = "No tiene una caja abierta. Debe abrir turno antes de vender.";
                return;
            }

            // Si el turno activo no se cerró el día anterior, bloquear y redirigir a cierre
            if (_turnoActivo.OpenedAt.Date < DateTime.UtcNow.Date)
            {
                _error = "El turno de caja no fue cerrado el día anterior. Debe realizar el arqueo y cierre antes de vender.";
                Navigation.NavigateTo("/caja/abrir");
                return;
            }

            // Asignar bodega fija del turno
            _warehouseId = _turnoActivo.WarehouseId;

            // Cargar datos auxiliares (clientes, categorías)
            _clientes = await ClientService.ListAsync(CancellationToken.None);
            if (!_clientes.Any())
            {
                var defaultClient = await ClientService.CreateAsync(new CreateClientRequest
                {
                    Name = "Consumidor Final",
                    DniType = DniType.cc,
                    IdentificationNumber = "222222222222",
                    Email = "consumidorfinal@erp.local",
                    City = "General"
                }, CancellationToken.None);
                if (defaultClient != null) _clientes.Add(defaultClient);
            }

            var categorias = await CategoriaService.List(new ListCategoriasRequest { PageNumber = 1, PageSize = 50 }, CancellationToken.None);
            _categorias = categorias.ToList();

            // No cargamos la lista de bodegas porque la bodega está fija por turno

            await RefreshCatalog();
        }
        catch (Exception ex)
        {
            _error = $"Error cargando datos iniciales: {ex.Message}";
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task RefreshCatalog()
    {
        try
        {
            if (_warehouseId > 0)
            {
                var catalogo  = await _saleService.SearchProductsForPosAsync(null, null, _warehouseId, 50, CancellationToken.None);
                if (catalogo.IsSuccess)
                {
                    _catalogProducts = catalogo.Value;
                }
                else
                {
                    _catalogProducts = [];
                }
            }
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            throw;
        }
        
    }

    private async Task OnWarehouseChanged()
    {
        _cart.Clear();
        await RefreshCatalog();
        await FocusBarcodeInput();
    }

    private void FilterCategory(int categoryId)
    {
        _selectedCategory = categoryId;
        _showCatalogGrid = true;
    }

    private async Task HandleBarcodeKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter")
        {
            await SubmitBarcodeInput();
        }
        else if (e.Key == "ArrowDown")
        {
            if (_showSearchResults && _searchResults.Any())
            {
                _selectedSearchResultIndex = (_selectedSearchResultIndex + 1) % _searchResults.Count;
            }
        }
        else if (e.Key == "ArrowUp")
        {
            if (_showSearchResults && _searchResults.Any())
            {
                _selectedSearchResultIndex = _selectedSearchResultIndex <= 0
                    ? _searchResults.Count - 1
                    : _selectedSearchResultIndex - 1;
            }
        }
        else if (e.Key == "F2")
        {
            await FocusBarcodeInput();
        }
        else if (e.Key == "F4")
        {
            OpenClientModal();
        }
        else if (e.Key == "F9")
        {
            if (_cart.Any() && !_saving)
                await ConfirmarVenta();
        }
        else if (e.Key == "Escape")
        {
            if (_showSearchResults)
                CloseSearchResults();
            else
                ClearBarcodeInput();
        }
    }

    private async Task SubmitBarcodeInput()
    {
        if (_showSearchResults && _searchResults.Any())
        {
            var index = _selectedSearchResultIndex >= 0 && _selectedSearchResultIndex < _searchResults.Count
                ? _selectedSearchResultIndex
                : 0;
            await SelectSearchResult(_searchResults[index]);
            return;
        }

        await ProcessBarcodeScan();
    }

    private enum SearchInputMode
    {
        Serial,
        Code,
        Text
    }

    private static SearchInputMode DetectSearchMode(string query)
    {
        // Serial / IMEI: números largos (ej. IMEI de 15 dígitos o serial numérico de 10+).
        if (query.Length >= 10 && query.All(char.IsDigit))
            return SearchInputMode.Serial;

        // SKU / código de barras: alfanumérico corto sin espacios.
        if (query.Length <= 20 && !query.Any(char.IsWhiteSpace))
            return SearchInputMode.Code;

        // Texto parcial: nombre, referencia, marca, atributos.
        return SearchInputMode.Text;
    }

    private static string GetSearchModeHint(string query)
    {
        var clean = query.Trim();
        if (clean.Length == 0)
            return string.Empty;

        return DetectSearchMode(clean) switch
        {
            SearchInputMode.Serial =>
                "Tipo detectado: Serial / IMEI. Se buscará la unidad física exacta (se agrega 1 unidad).",
            SearchInputMode.Code =>
                "Tipo detectado: SKU / Código. Se buscará coincidencia exacta y variantes similares.",
            _ =>
                "Búsqueda por texto: se buscará por nombre, marca, atributos o código parcial."
        };
    }

    private async Task OnBarcodeInputChanged()
    {
        _error = null;
        _scanSuccessMessage = null;
        _searchPerformed = false;

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        var query = _barcodeInput?.Trim() ?? string.Empty;
        if (query.Length == 0)
        {
            CloseSearchResults();
            return;
        }

        try
        {
            // Pequeño debounce para no consultar en cada tecla mientras se escribe texto.
            await Task.Delay(250, ct);
            if (ct.IsCancellationRequested)
                return;

            if (!string.Equals(query, _barcodeInput?.Trim(), StringComparison.Ordinal))
                return;

            await SearchProductsUnified(query, ct);
        }
        catch (OperationCanceledException)
        {
            // Otra pulsación canceló esta búsqueda.
        }
    }

    private async Task SearchProductsUnified(string query, CancellationToken cancellationToken = default)
    {
        if (_warehouseId <= 0 || string.IsNullOrWhiteSpace(query))
        {
            CloseSearchResults();
            return;
        }

        var mode = DetectSearchMode(query);
        var results = new List<BarcodeLookupResultDto>();

        // Primero intentamos coincidencia exacta (serial, código de barras o SKU).
        var exactResult = await _saleService.LookupProductByBarcodeAsync(query, _warehouseId, cancellationToken);
        if (cancellationToken.IsCancellationRequested)
            return;

        if (exactResult.IsSuccess && exactResult.Value != null)
        {
            results.Add(exactResult.Value);
        }

        // Para SKU/código y texto parcial mostramos también las variantes que coincidan.
        if (mode != SearchInputMode.Serial)
        {
            var searchResult = await _saleService.SearchProductsForPosAsync(query, null, _warehouseId, 12, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
                return;

            if (searchResult.IsSuccess && searchResult.Value != null)
            {
                var exactVariantId = exactResult.IsSuccess ? exactResult.Value?.ProductoVarianteId : null;
                foreach (var item in searchResult.Value)
                {
                    if (exactVariantId != null && item.ProductoVarianteId == exactVariantId)
                        continue;
                    results.Add(item);
                }
            }
        }

        if (cancellationToken.IsCancellationRequested ||
            !string.Equals(query, _barcodeInput?.Trim(), StringComparison.Ordinal))
            return;

        _searchResults = results;
        _selectedSearchResultIndex = results.Count > 0 ? 0 : -1;
        _showSearchResults = results.Count > 0;
        _searchPerformed = true;
    }

    private void CloseSearchResults()
    {
        _showSearchResults = false;
        _searchResults = new();
        _selectedSearchResultIndex = -1;
    }

    private static string FormatAttributes(BarcodeLookupResultDto result)
    {
        if (string.IsNullOrWhiteSpace(result.Atributos))
            return string.Empty;

        var raw = result.Atributos.Trim();
        if (!raw.StartsWith('{'))
            return raw;

        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return raw;

            var pairs = new List<string>();
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var value = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString()
                    : prop.Value.ToString();
                if (!string.IsNullOrWhiteSpace(value))
                    pairs.Add($"{prop.Name}: {value}");
            }
            return string.Join(" · ", pairs);
        }
        catch (JsonException)
        {
            return raw;
        }
    }

    private async Task ProcessBarcodeScan()
    {
        if (string.IsNullOrWhiteSpace(_barcodeInput))
            return;

        var query = _barcodeInput.Trim();
        _error = null;
        _scanSuccessMessage = null;

        if (_warehouseId <= 0)
        {
            _error = "Seleccione una bodega antes de escanear.";
            await PlayAudioError();
            return;
        }

        _searchCts?.Cancel();
        var resultado = await _saleService.LookupProductByBarcodeAsync(query, _warehouseId, CancellationToken.None);

        if (resultado.IsFailure)
        {
            _error = resultado.Error.Message + $" Si el producto está en otra bodega, solicite un traspaso a '{_turnoActivo!.WarehouseName}' antes de venderlo aquí.";
            await PlayAudioError();
            _barcodeInput = "";
            CloseSearchResults();
            await FocusBarcodeInput();
            return;
        }

        var match = resultado.Value;
        if (match == null)
        {
            // Si el usuario escribió un nombre o código parcial y presionó Enter
            // antes de que terminara el debounce, mostramos las coincidencias
            // en lugar de reportar un error inmediato.
            if (DetectSearchMode(query) != SearchInputMode.Serial)
            {
                var busqueda = await _saleService.SearchProductsForPosAsync(query, null, _warehouseId, 12, CancellationToken.None);
                if (busqueda.IsSuccess && busqueda.Value != null && busqueda.Value.Any())
                {
                    _searchResults = busqueda.Value;
                    _selectedSearchResultIndex = 0;
                    _showSearchResults = true;
                    _searchPerformed = true;
                    await FocusBarcodeInput();
                    return;
                }
            }

            _error = DetectSearchMode(query) == SearchInputMode.Serial
                ? $"No se encontró el serial '{query}' disponible en '{_turnoActivo?.WarehouseName}'. Verifique el serial o consulte si está en otra bodega."
                : $"No se encontró ningún producto con '{query}'. Puede buscar por nombre, SKU o código de barras.";
            await PlayAudioError();
            _barcodeInput = "";
            CloseSearchResults();
            await FocusBarcodeInput();
            return;
        }

        if (match.AvailableStock <= 0)
        {
            _error = $"{match.Name}: no hay unidades disponibles en esta bodega (revise bloqueos por auditoría o stock).";
            await PlayAudioError();
            _barcodeInput = "";
            CloseSearchResults();
            await FocusBarcodeInput();
            return;
        }

        if (match.RequiereSerial && string.IsNullOrWhiteSpace(match.Serial))
        {
            await OpenSerialCaptureModalAsync(match);
            return;
        }

        if (!TryAddProductToCart(match, out var cartError))
        {
            _error = cartError;
            await PlayAudioError();
            _barcodeInput = "";
            CloseSearchResults();
            await FocusBarcodeInput();
            return;
        }

        _scanSuccessMessage = $"✓ {match.Name} agregado al carrito.";
        _barcodeInput = "";
        CloseSearchResults();
        await PlayAudioSuccess();
        await FocusBarcodeInput();
    }

    /// <summary>
    /// Agrega un producto al carrito respetando si requiere serial y el stock disponible.
    /// - Producto serializado: siempre requiere un serial capturado. La línea guarda ese
    ///   serial como primera unidad; si se aumenta la cantidad, el backend completa las
    ///   restantes por FIFO automático.
    /// - Producto sin serial: suma unidades sueltas.
    /// </summary>
    private bool TryAddProductToCart(BarcodeLookupResultDto result, out string? errorMessage)
    {
        errorMessage = null;
        var varianteId = result.ProductoVarianteId ?? 0;
        var serial = string.IsNullOrWhiteSpace(result.Serial) ? null : result.Serial.Trim();

        if (result.RequiereSerial && serial == null)
        {
            errorMessage = $"Debe capturar o escanear el serial de '{result.Name}'.";
            return false;
        }

        if (serial != null)
        {
            if (_cart.Any(l => l.ProductoVarianteId == varianteId &&
                               string.Equals(l.SerialNumber, serial, StringComparison.OrdinalIgnoreCase)))
            {
                errorMessage = $"El serial '{serial}' ya está en el carrito.";
                return false;
            }

            var totalEnCarrito = _cart
                .Where(l => l.ProductoVarianteId == varianteId)
                .Sum(l => l.Quantity);
            if (totalEnCarrito + 1 > result.AvailableStock)
            {
                errorMessage = $"Stock insuficiente para '{result.Name}'. Disponible: {result.AvailableStock}, en carrito: {totalEnCarrito}.";
                return false;
            }

            _cart.Add(new PosCartLineForm
            {
                ProductoVarianteId = varianteId,
                ProductName = result.Name,
                ProductCode = result.SKU ?? result.CodigoBarras ?? result.Code,
                SerialNumber = serial,
                RequiereSerial = result.RequiereSerial,
                Quantity = 1,
                UnitPrice = result.PrecioVenta,
                TaxRate = result.PorcentajeIVA
            });
        }
        else
        {
            var existingLine = _cart.FirstOrDefault(c =>
                c.ProductoVarianteId == varianteId && string.IsNullOrEmpty(c.SerialNumber));
            var totalEnCarrito = _cart
                .Where(l => l.ProductoVarianteId == varianteId)
                .Sum(l => l.Quantity);
            if (totalEnCarrito + 1 > result.AvailableStock)
            {
                errorMessage = $"Stock insuficiente para '{result.Name}'. Disponible: {result.AvailableStock}, en carrito: {totalEnCarrito}.";
                return false;
            }

            if (existingLine != null)
            {
                existingLine.Quantity += 1;
                existingLine.RequiereSerial = result.RequiereSerial;
            }
            else
            {
                _cart.Add(new PosCartLineForm
                {
                    ProductoVarianteId = varianteId,
                    ProductName = result.Name,
                    ProductCode = result.SKU ?? result.CodigoBarras ?? result.Code,
                    SerialNumber = null,
                    RequiereSerial = result.RequiereSerial,
                    Quantity = 1,
                    UnitPrice = result.PrecioVenta,
                    TaxRate = result.PorcentajeIVA
                });
            }
        }

        if (_paymentMethod == PaymentMethod.Cash && (_paymentAmount == 0 || _paymentAmount < CartTotal))
        {
            _paymentAmount = CartTotal;
        }

        return true;
    }

    private async Task AddProductFromCatalog(BarcodeLookupResultDto prod)
    {
        _error = null;
        _scanSuccessMessage = null;

        if (prod.AvailableStock <= 0)
        {
            _error = $"{prod.Name}: no hay unidades disponibles en esta bodega (revise bloqueos por auditoría o stock).";
            return;
        }

        if (prod.RequiereSerial && string.IsNullOrWhiteSpace(prod.Serial))
        {
            await OpenSerialCaptureModalAsync(prod);
            return;
        }

        if (!TryAddProductToCart(prod, out var cartError))
        {
            _error = cartError;
            return;
        }

        _scanSuccessMessage = $"✓ {prod.Name} agregado al carrito.";
    }

    private async Task OpenSerialCaptureModalAsync(BarcodeLookupResultDto product)
    {
        _searchCts?.Cancel();
        _barcodeInput = "";
        _searchPerformed = false;
        CloseSearchResults();

        _error = null;
        _scanSuccessMessage = null;
        _pendingSerialProduct = product;
        _serialCaptureInput = "";
        _serialCaptureError = null;
        _validatingSerial = false;
        _showSerialModal = true;

        StateHasChanged();
        await Task.Yield();
        await FocusSerialInput();
    }

    private async Task CloseSerialCaptureModal()
    {
        _showSerialModal = false;
        _pendingSerialProduct = null;
        _serialCaptureInput = null;
        _serialCaptureError = null;
        _validatingSerial = false;
        await FocusBarcodeInput();
    }

    private async Task HandleSerialModalKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter")
            await ConfirmSerialCapture();
        else if (e.Key == "Escape")
            await CloseSerialCaptureModal();
    }

    private async Task ConfirmSerialCapture()
    {
        if (_validatingSerial || _pendingSerialProduct == null)
            return;

        _serialCaptureError = null;
        var serial = _serialCaptureInput?.Trim();
        if (string.IsNullOrWhiteSpace(serial))
        {
            _serialCaptureError = "Escanee o escriba el serial/IMEI del producto.";
            await FocusSerialInput();
            return;
        }

        var varianteId = _pendingSerialProduct.ProductoVarianteId ?? 0;
        if (_cart.Any(l => l.ProductoVarianteId == varianteId &&
                           string.Equals(l.SerialNumber, serial, StringComparison.OrdinalIgnoreCase)))
        {
            _serialCaptureError = $"El serial '{serial}' ya está en el carrito.";
            await FocusSerialInput();
            return;
        }

        _validatingSerial = true;
        try
        {
            var resultado = await _saleService.LookupProductByBarcodeAsync(serial, _warehouseId, CancellationToken.None);
            if (resultado.IsFailure)
            {
                _serialCaptureError = resultado.Error.Message;
                return;
            }

            var match = resultado.Value;
            if (match == null || string.IsNullOrWhiteSpace(match.Serial))
            {
                _serialCaptureError = $"No se encontró el serial '{serial}' en la bodega actual.";
                return;
            }

            if (match.ProductoVarianteId != varianteId)
            {
                _serialCaptureError = $"El serial '{serial}' pertenece a '{match.Name}', no al producto seleccionado.";
                return;
            }

            if (!TryAddProductToCart(match, out var cartError))
            {
                _serialCaptureError = cartError;
                return;
            }

            _showSerialModal = false;
            _pendingSerialProduct = null;
            _serialCaptureInput = null;
            _serialCaptureError = null;
            _scanSuccessMessage = $"✓ {match.Name} agregado al carrito (Serial: {match.Serial}).";
            await PlayAudioSuccess();
            await FocusBarcodeInput();
        }
        finally
        {
            _validatingSerial = false;
        }
    }

    private async Task FocusSerialInput()
    {
        try
        {
            await JS.InvokeVoidAsync("erpPos.focusInput", "serial-capture-input");
        }
        catch {}
    }

    private void ClearBarcodeInput()
    {
        _searchCts?.Cancel();
        _barcodeInput = "";
        _error = null;
        _searchPerformed = false;
        CloseSearchResults();
    }

    private void ClearCart()
    {
        _cart.Clear();
        _paymentAmount = 0;
        _error = null;
    }

    private void DecrementLine(PosCartLineForm line)
    {
        line.Quantity = Math.Max(1, line.Quantity - 1);
        if (_paymentMethod == PaymentMethod.Cash && _paymentAmount > CartTotal)
            _paymentAmount = CartTotal;
    }

    private async Task IncrementLine(PosCartLineForm line)
    {
        _error = null;
        // Se ajustó para consultar stock por variante si el servicio lo soporta o manteniendo el método de validación
        var available = await _saleService.GetAvailableStockAsync(line.ProductoVarianteId, _warehouseId, CancellationToken.None);
        var totalEnCarrito = _cart
            .Where(l => l.ProductoVarianteId == line.ProductoVarianteId)
            .Sum(l => l.Quantity);
        if (totalEnCarrito + 1 > available)
        {
            _error = $"{line.ProductName}: no hay más unidades disponibles en esta bodega.";
            await PlayAudioError();
            return;
        }

        line.Quantity++;
        if (_paymentMethod == PaymentMethod.Cash)
            _paymentAmount = CartTotal;
    }
    
    private async Task SelectSearchResult(BarcodeLookupResultDto result)
    {
        _error = null;
        _scanSuccessMessage = null;

        if (result.AvailableStock <= 0)
        {
            _error = $"{result.Name}: no hay unidades disponibles en esta bodega (revise bloqueos por auditoría o stock).";
            await PlayAudioError();
            return;
        }

        if (result.RequiereSerial && string.IsNullOrWhiteSpace(result.Serial))
        {
            await OpenSerialCaptureModalAsync(result);
            return;
        }

        if (!TryAddProductToCart(result, out var cartError))
        {
            _error = cartError;
            await PlayAudioError();
            return;
        }

        _scanSuccessMessage = $"✓ {result.Name} agregado al carrito.";
        _searchCts?.Cancel();
        _barcodeInput = "";
        _searchPerformed = false;
        CloseSearchResults();
        await PlayAudioSuccess();
        await FocusBarcodeInput();
    }

    private void RemoveLine(PosCartLineForm line)
    {
        _cart.Remove(line);
        if (_paymentMethod == PaymentMethod.Cash && _paymentAmount > CartTotal)
            _paymentAmount = CartTotal;
    }

    private void SetPaymentMethod(PaymentMethod method)
    {
        _paymentMethod = method;
        if (method == PaymentMethod.Cash)
            _paymentAmount = CartTotal;
        else if (method == PaymentMethod.Credit)
            _paymentAmount = 0;
        else
            _paymentAmount = CartTotal;
    }

    private void SetDefaultClient()
    {
        var defaultClient = _clientes.FirstOrDefault(c => c.IdentificationNumber == "222222222222" || c.Name.Contains("Consumidor Final"));
        if (defaultClient != null)
        {
            _clientId = defaultClient.Id;
        }
        else if (_clientes.Any())
        {
            _clientId = _clientes[0].Id;
        }
    }

    private void OpenClientModal()
    {
        _clientSearchText = "";
        _showClientModal = true;
    }

    private void SelectClient(ClientSummaryDto client)
    {
        _clientId = client.Id;
        _showClientModal = false;
    }

    private async Task CreateAndSelectClient()
    {
        if (string.IsNullOrWhiteSpace(_newClientName) || string.IsNullOrWhiteSpace(_newClientDoc))
        {
            _error = "El nombre y documento del cliente son obligatorios.";
            return;
        }

        try
        {
            var newClient = await ClientService.CreateAsync(new CreateClientRequest
            {
                Name = _newClientName,
                DniType = _newClientDniType,
                IdentificationNumber = _newClientDoc,
                Email = _newClientEmail,
                PhoneNumber = _newClientPhone
            }, CancellationToken.None);

            if (newClient != null)
            {
                _clientes.Insert(0, newClient);
                _clientId = newClient.Id;
                _showClientModal = false;
                _newClientName = "";
                _newClientDoc = "";
                _newClientEmail = "";
                _newClientPhone = "";
            }
        }
        catch (Exception ex)
        {
            _error = $"Error creando cliente: {ex.Message}";
        }
    }

    private async Task ConfirmarVenta()
    {
        // Evita doble envío (doble clic o doble F9) mientras la venta se está procesando.
        if (_saving)
            return;

        if (!_cart.Any())
        {
            _error = "Agregue al menos un producto a la venta.";
            await PlayAudioError();
            return;
        }

        if (_clientId <= 0)
        {
            _error = "Seleccione un cliente antes de confirmar la venta.";
            await PlayAudioError();
            return;
        }

        if (_warehouseId <= 0)
        {
            _error = "Seleccione una bodega de despacho.";
            await PlayAudioError();
            return;
        }

        if (_turnoActivo is null)
        {
            _error = "No tiene una caja abierta. Debe abrir turno antes de vender.";
            await PlayAudioError();
            return;
        }

        if (_paymentMethod == PaymentMethod.Cash && _paymentAmount < CartTotal)
        {
            _error = $"El monto recibido ({_paymentAmount:C0}) es menor que el total de la venta ({CartTotal:C0}).";
            await PlayAudioError();
            return;
        }

        var lineaSinSerial = _cart.FirstOrDefault(l => l.RequiereSerial && string.IsNullOrWhiteSpace(l.SerialNumber));
        if (lineaSinSerial != null)
        {
            _error = $"Capture el serial de '{lineaSinSerial.ProductName}' antes de confirmar la venta.";
            await PlayAudioError();
            return;
        }

        _saving = true;
        _error = null;

        try
        {
            var request = new CreateSaleRequest
            {
                ClientId = _clientId,
                WarehouseId = _turnoActivo.WarehouseId,
                StoreId = _turnoActivo.StoreId,
                PosShiftId = _turnoActivo.ShiftId,
                PosTerminalId = _turnoActivo.PosTerminalId,
                Notes = _notes,
                _CreatorAuth0Id = _currentUserId,
                PaymentAmount = _paymentMethod == PaymentMethod.Credit ? 0 : Math.Min(_paymentAmount, CartTotal),
                CashReceived = _paymentMethod == PaymentMethod.Cash ? _paymentAmount : null,
                PaymentMethod = _paymentMethod,
                Lines = _cart.Select(c => new SaleLineRequest
                {
                    ProductoVarianteId = c.ProductoVarianteId, 
                    Quantity = c.Quantity,
                    UnitPrice = c.UnitPrice,
                    TaxRate = c.TaxRate,
                    SerialNumber = string.IsNullOrWhiteSpace(c.SerialNumber) ? null : c.SerialNumber.Trim()
                }).ToList()
            };

            var resultado = await _saleService.CreateAsync(request, CancellationToken.None);

            if (resultado.IsFailure)
            {
                _error = resultado.Error.Message; // aquí es donde por fin vas a ver la excepción real
                await PlayAudioError();
                return;
            }

            _completedSale = resultado.Value;
            _showReceiptModal = true;
            _cart.Clear();
            _paymentAmount = 0;
            _notes = null;

            await PlayAudioSuccess();
            await RefreshCatalog();
        }
        catch (Exception ex)
        {
            _error = ex.Message;
            await PlayAudioError();
        }
        finally
        {
            _saving = false;
        }
    }
    
    private async Task PrintReceipt()
    {
        await JS.InvokeVoidAsync("erpPos.printReceipt");
    }

    private async Task CloseReceiptModal()
    {
        _showReceiptModal = false;
        _completedSale = null;
        await FocusBarcodeInput();
    }

    private async Task FocusBarcodeInput()
    {
        try
        {
            await JS.InvokeVoidAsync("erpPos.focusInput", "barcode-scanner-input");
        }
        catch {}
    }

    private async Task PlayAudioSuccess()
    {
        if (_soundEnabled)
        {
            try
            {
                await JS.InvokeVoidAsync("erpAudio.playSuccess");
            }
            catch {}
        }
    }

    private async Task PlayAudioError()
    {
        if (_soundEnabled)
        {
            try
            {
                await JS.InvokeVoidAsync("erpAudio.playError");
            }
            catch {}
        }
    }
}