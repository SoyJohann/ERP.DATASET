using ERP.DATA.DependencyInjections;
using ERP.DATA.Repositories;
using ERP.DATA.Services.AIService;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace ERP.Tests.AI;

public class AiDependencyInjectionTests
{
    private static IConfiguration Config(Dictionary<string, string?> valores)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(valores)
            .Build();

    private static void RegistrarContexto(IServiceCollection services)
        => services.AddDbContextFactory<MainDataContext>(options =>
            options.UseInMemoryDatabase(Guid.NewGuid().ToString()));

    [Fact]
    public void AddErpAi_RegistraClienteServicioYHerramientas()
    {
        var config = Config(new()
        {
            ["AI:Endpoint"] = "http://localhost:11434/v1",
            ["AI:ApiKey"] = "",
            ["AI:ModelId"] = "modelo-test",
            ["AI:Temperature"] = "0.3",
            ["AI:MaxHistorialMensajes"] = "7"
        });

        var services = new ServiceCollection();
        RegistrarContexto(services);
        services.AddErpAi(config);

        using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetService<IChatClient>());
        Assert.NotNull(provider.GetService<ErpAiTools>());
        Assert.NotNull(provider.GetService<AsistenteIaService>());

        var options = provider.GetRequiredService<IOptions<AiOptions>>().Value;
        Assert.Equal("http://localhost:11434/v1", options.Endpoint);
        Assert.Equal("modelo-test", options.ModelId);
        Assert.Equal(0.3f, options.Temperature);
        Assert.Equal(7, options.MaxHistorialMensajes);
    }

    [Fact]
    public void AddErpAi_EnlazaLaSeccionAI_ConValoresPorDefectoSiFalta()
    {
        var services = new ServiceCollection();
        services.AddErpAi(Config(new()));

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<AiOptions>>().Value;

        Assert.Equal("http://localhost:11434/v1", options.Endpoint);
        Assert.Equal("llama3.2", options.ModelId);
        Assert.Equal(20, options.MaxHistorialMensajes);
        Assert.True(options.HabilitarHerramientas);
        Assert.Equal(-5, options.ZonaHorariaOffsetHoras);
        Assert.False(string.IsNullOrWhiteSpace(options.SystemPrompt));
    }

    [Fact]
    public void AddErpAi_EndpointInvalido_FallaAlResolverElCliente()
    {
        var services = new ServiceCollection();
        services.AddErpAi(Config(new()
        {
            ["AI:Endpoint"] = "esto-no-es-una-uri"
        }));

        using var provider = services.BuildServiceProvider();

        Assert.ThrowsAny<Exception>(() => provider.GetRequiredService<IChatClient>());
    }
}
