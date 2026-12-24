using ERP.TRAN.CrossLayers.API.AI.Requests;
using ERP.TRAN.CrossLayers.API.AI.Responses;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace ERP.DATA.Services.AIService;

/// <summary>
/// Servicio de práctica sobre Microsoft.Extensions.AI.
/// No conoce OpenAI ni Ollama: solo habla con IChatClient.
/// Cambiar de proveedor es cambiar configuración, no este archivo.
/// </summary>
public sealed class AsistenteIaService
{
    private readonly IChatClient _chatClient;
    private readonly AiOptions _options;
    private readonly List<AITool> _herramientas;

    public AsistenteIaService(
        IChatClient chatClient,
        IOptions<AiOptions> options,
        ErpAiTools? herramientas = null)
    {
        _options = options.Value;
        _herramientas = herramientas?.CrearHerramientas().ToList() ?? [];

        // Cuando hay herramientas, envolvemos el cliente con FunctionInvokingChatClient:
        // él ejecuta el ciclo "el modelo pide una función → la ejecutamos → devolvemos
        // el resultado al modelo" sin que AsistenteIaService tenga que hacerlo a mano.
        // El IChatClient que llega por DI es solo el transporte (Gemini/OpenAI/Groq/Ollama).
        _chatClient = _options.HabilitarHerramientas && _herramientas.Count > 0
            ? new FunctionInvokingChatClient(chatClient)
            : chatClient;
    }

    public async Task<PreguntarIaResponse> PreguntarAsync(
        PreguntarIaRequest request,
        CancellationToken cancellationToken = default)
    {
        var mensajes = new List<ChatMessage>
        {
            new(ChatRole.System, _options.SystemPrompt)
        };

        // Reenviamos solo los últimos N mensajes para no disparar el costo
        // y evitar reventar la ventana de contexto del modelo.
        var historial = request.Historial ?? [];
        foreach (var mensaje in historial.TakeLast(_options.MaxHistorialMensajes))
        {
            mensajes.Add(new ChatMessage(ToChatRole(mensaje.Rol), mensaje.Contenido));
        }

        mensajes.Add(new ChatMessage(ChatRole.User, request.Pregunta));

        var opciones = new ChatOptions
        {
            ModelId = _options.ModelId,
            Temperature = _options.Temperature
        };

        if (_options.HabilitarHerramientas && _herramientas.Count > 0)
        {
            opciones.Tools = _herramientas;
        }

        var respuesta = await _chatClient.GetResponseAsync(mensajes, opciones, cancellationToken);

        return new PreguntarIaResponse
        {
            Respuesta = respuesta.Text ?? string.Empty,
            Modelo = respuesta.ModelId ?? _options.ModelId,
            TokensEntrada = respuesta.Usage?.InputTokenCount,
            TokensSalida = respuesta.Usage?.OutputTokenCount
        };
    }

    private static ChatRole ToChatRole(string rol) =>
        rol.Trim().ToLowerInvariant() switch
        {
            "assistant" or "asistente" => ChatRole.Assistant,
            "system" or "sistema" => ChatRole.System,
            _ => ChatRole.User
        };
}
