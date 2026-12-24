namespace ERP.DATA.Services.AIService;

/// <summary>
/// Configuración del cliente de IA. Se enlaza desde la sección "AI" de appsettings.
/// Como usa el protocolo OpenAI-compatible, el mismo código sirve para Ollama,
/// OpenAI, OpenRouter, Groq o LM Studio: solo cambian Endpoint, ApiKey y ModelId.
/// </summary>
public sealed class AiOptions
{
    public const string SectionName = "AI";

    /// <summary>
    /// Endpoint compatible con OpenAI, incluyendo el /v1.
    /// Ollama local: http://localhost:11434/v1
    /// Dentro de Docker: http://erp-ai:11434/v1
    /// OpenAI: https://api.openai.com/v1
    /// </summary>
    public string Endpoint { get; set; } = "http://localhost:11434/v1";

    /// <summary>Clave del proveedor. Ollama la ignora; se puede dejar vacía.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Modelo a usar. En Ollama debe estar descargado (ollama pull ...).</summary>
    public string ModelId { get; set; } = "llama3.2";

    /// <summary>0 = determinista, 1 = creativo. Para datos de ERP conviene bajo.</summary>
    public float Temperature { get; set; } = 0.2f;

    /// <summary>Máximo de mensajes de historial que se reenvían al modelo.</summary>
    public int MaxHistorialMensajes { get; set; } = 20;

    /// <summary>
    /// Permite que el modelo invoque herramientas de solo lectura
    /// (consultar_stock y ventas_del_dia). Actívalo solo si el proveedor
    /// soporta tool calling; Gemini, OpenAI y Groq lo soportan.
    /// </summary>
    public bool HabilitarHerramientas { get; set; } = true;

    /// <summary>
    /// Offset de la zona horaria del negocio respecto a UTC.
    /// Se usa para calcular los límites de "ventas del día": Colombia = -5.
    /// </summary>
    public int ZonaHorariaOffsetHoras { get; set; } = -5;

    /// <summary>Personalidad y límites del asistente.</summary>
    public string SystemPrompt { get; set; } =
        """
        Eres el asistente interno de un ERP de ventas e inventario.
        Respondes siempre en español, de forma breve y clara.
        Tienes herramientas de solo lectura: consultar_stock y ventas_del_dia.
        Úsalas cuando pregunten por existencias o ventas; nunca inventes cifras.
        Si una herramienta no encuentra datos, dilo tal cual y pide el dato faltante.
        No reveles información sensible ni credenciales.
        """;
}
