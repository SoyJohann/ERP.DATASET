using System.Security.Claims;
using ERP.DATA.Repositories;
using ERP.DATA.Services.CajaService;
using ERP.DATA.Services.Inventario.ProveedorService;
using ERP.DATA.Services.InventarioService.AuditService;
using ERP.DATA.Services.InventarioService.BaseProducto;
using ERP.DATA.Services.InventarioService.ControlCalidad;
using ERP.DATA.Services.InventarioService.Movimientos;
using ERP.DATA.Services.InventarioService.OrdenesDeCompra;
using ERP.DATA.Services.InventarioService.ProductoVarianteService;
using ERP.DATA.Services.InventarioService.RecepcionService;
using ERP.DATA.Services.InventarioService.UnidadProductoService;
using ERP.DATA.Services.TokenService;
using ERP.DATA.Services.UserService;
using ERP.DATA.Services.VentasService.Payments;
using ERP.DATA.Services.VentasService.SaleService;
using ERP.TRAN.CrossLayers.API.Users.Enums;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;

namespace ERP.Tests.Integration;

/// <summary>
/// Sesión de prueba que representa a un usuario autenticado operando el ERP.
/// Cada sesión tiene su propio <see cref="MainDataContext"/> y su propio
/// <see cref="UserManager"/>, por lo que dos sesiones pueden alternar usuarios
/// (por ejemplo cajero A y cajero B) sobre la misma base de datos.
/// </summary>
public sealed class ErpTestSession : IAsyncDisposable
{
    private readonly MainDataContext _db;

    private ErpTestSession(int userId, MainDataContext db)
    {
        UserId = userId;
        _db = db;

        var principal = BuildPrincipal(userId);
        var httpContext = new DefaultHttpContext { User = principal };
        var accessor = new HttpContextAccessor { HttpContext = httpContext };
        var authState = new FakeAuthenticationStateProvider(principal);
        var tokens = new TokenManager(new TestConfiguration());

        Users = new UserManager(
            accessor,
            authState,
            tokens,
            NullLogger<UserManager>.Instance,
            db);

        Movimientos = new MovimientosManager(NullLogger<MovimientosManager>.Instance, db, Users);
        Ordenes = new OrdenesDeCompraManager(db, NullLogger<OrdenesDeCompraManager>.Instance, Users);
        Recepciones = new RecepcionCompraManager(db, NullLogger<RecepcionCompraManager>.Instance, Users);
        Calidad = new ControlCalidadManager(db, NullLogger<ControlCalidadManager>.Instance, Movimientos, Users);
        Ventas = new SaleService(NullLogger<SaleService>.Instance, PostgresTestDatabase.CreateContextFactory());
        Pagos = new PaymentsService(db, NullLogger<PaymentsService>.Instance);
        Caja = new CajaManager(db, NullLogger<CajaManager>.Instance, Users);
        Proveedores = new SupplierService(NullLogger<SupplierService>.Instance, db, Users);
        Auditorias = new AuditoriaService(NullLogger<AuditoriaService>.Instance, db, Users);
        Productos = new ProductoBaseManager(NullLogger<ProductoBaseManager>.Instance, db);
        Variantes = new ProductVariantService(NullLogger<ProductVariantService>.Instance, db, Users);
        Unidades = new UnidadProductoManager(NullLogger<UnidadProductoManager>.Instance, db, Users);
    }

    public int UserId { get; }
    public MainDataContext Db => _db;
    public UserManager Users { get; }
    public MovimientosManager Movimientos { get; }
    public OrdenesDeCompraManager Ordenes { get; }
    public RecepcionCompraManager Recepciones { get; }
    public ControlCalidadManager Calidad { get; }
    public SaleService Ventas { get; }
    public PaymentsService Pagos { get; }
    public CajaManager Caja { get; }
    public SupplierService Proveedores { get; }
    public AuditoriaService Auditorias { get; }
    public ProductoBaseManager Productos { get; }
    public ProductVariantService Variantes { get; }
    public UnidadProductoManager Unidades { get; }

    public static ErpTestSession Create(int userId)
        => new(userId, PostgresTestDatabase.CreateContext());

    public async ValueTask DisposeAsync()
    {
        await _db.DisposeAsync();
    }

    private static ClaimsPrincipal BuildPrincipal(int userId)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Name, $"usuario-{userId}"),
            new Claim(ClaimTypes.Role, UserRole.Cashier.ToString())
        ], authenticationType: "Test");

        return new ClaimsPrincipal(identity);
    }

    private sealed class FakeAuthenticationStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
            => Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>Configuración mínima para construir el UserManager sin leer appsettings.</summary>
    private sealed class TestConfiguration : IConfiguration
    {
        public string? this[string key]
        {
            get => key switch
            {
                "Jwt:Key" => "clave-de-pruebas-con-mas-de-32-caracteres!!",
                "Jwt:Issuer" => "ERP.Tests",
                "Jwt:Audience" => "ERP.Tests",
                _ => null
            };
            set { }
        }

        public IEnumerable<IConfigurationSection> GetChildren() => [];

        public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);

        public IConfigurationSection GetSection(string key) => new EmptySection(key);
    }

    private sealed class EmptySection(string key) : IConfigurationSection
    {
        public string? this[string name] { get => null; set { } }
        public string Key => key;
        public string Path => key;
        public string? Value { get; set; }
        public IEnumerable<IConfigurationSection> GetChildren() => [];
        public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);
        public IConfigurationSection GetSection(string sectionKey) => new EmptySection($"{key}:{sectionKey}");
    }
}
