using Microsoft.Extensions.AI;

namespace ERP.Tests.AI;

/// <summary>
/// Cliente falso: permite probar AsistenteIaService sin red, sin API key
/// y sin depender de Ollama/OpenAI. Esta es una de las ventajas de IChatClient.
/// </summary>
internal sealed class FakeChatClient : IChatClient
{
    private readonly Queue<ChatResponse> _respuestasEncoladas = new();

    public List<ChatMessage> MensajesRecibidos { get; private set; } = [];

    /// <summary>Mensajes recibidos en cada llamada (útil para el ciclo de herramientas).</summary>
    public List<List<ChatMessage>> MensajesPorLlamada { get; } = [];

    public ChatOptions? OpcionesRecibidas { get; private set; }
    public List<ChatOptions?> OpcionesPorLlamada { get; } = [];
    public CancellationToken TokenRecibido { get; private set; }
    public int Llamadas { get; private set; }

    public ChatResponse Respuesta { get; set; } =
        new(new ChatMessage(ChatRole.Assistant, "respuesta fake"));

    public Exception? Excepcion { get; set; }

    /// <summary>Encola respuestas que se devolverán en orden antes de usar <see cref="Respuesta"/>.</summary>
    public void Encolar(params ChatResponse[] respuestas)
    {
        foreach (var respuesta in respuestas)
        {
            _respuestasEncoladas.Enqueue(respuesta);
        }
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> chatMessages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Llamadas++;
        MensajesRecibidos = chatMessages.ToList();
        MensajesPorLlamada.Add(MensajesRecibidos);
        OpcionesRecibidas = options;
        OpcionesPorLlamada.Add(options);
        TokenRecibido = cancellationToken;

        if (Excepcion is not null)
        {
            throw Excepcion;
        }

        return Task.FromResult(
            _respuestasEncoladas.Count > 0 ? _respuestasEncoladas.Dequeue() : Respuesta);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> chatMessages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("El fake solo implementa respuestas completas.");

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
