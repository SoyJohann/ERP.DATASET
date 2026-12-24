using ERP.DATA.Services.AIService;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenAI;
using System.ClientModel;

namespace ERP.DATA.DependencyInjections;

public static class AiDependencyInjection
{
    /// <summary>
    /// Registra IChatClient (Microsoft.Extensions.AI) apuntando a cualquier endpoint
    /// compatible con OpenAI. Por defecto, Ollama local.
    /// </summary>
    public static IServiceCollection AddErpAi(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Enlaza la sección "AI" de appsettings.json.
        // Se puede sobreescribir con variables de entorno: AI__Endpoint, AI__ApiKey, AI__ModelId...
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.SectionName));

        services.AddChatClient(sp =>
        {
            var options = sp.GetRequiredService<IOptions<AiOptions>>().Value;

            // El SDK de OpenAI exige una credencial no vacía. Ollama no valida la clave,
            // así que usamos un valor dummy cuando no hay API key configurada.
            var apiKey = string.IsNullOrWhiteSpace(options.ApiKey) ? "local-no-key" : options.ApiKey;

            var openAiClient = new OpenAIClient(
                new ApiKeyCredential(apiKey),
                new OpenAIClientOptions { Endpoint = new Uri(options.Endpoint) });

            // Adapta el cliente de OpenAI a la abstracción IChatClient.
            // A partir de aquí, el resto del ERP no sabe qué proveedor hay detrás.
            // No envolvemos aquí con UseFunctionInvocation: AsistenteIaService lo hace
            // para que el ciclo de herramientas sea parte del servicio y sea testeable.
            return openAiClient
                .GetChatClient(options.ModelId)
                .AsIChatClient();
        });

        // Herramientas de solo lectura (stock y ventas) que el modelo puede invocar.
        services.AddTransient<ErpAiTools>();

        services.AddTransient<AsistenteIaService>();

        return services;
    }
}
