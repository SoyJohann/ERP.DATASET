namespace ERP.TRAN.CrossLayers.API.AI.Requests;

/// <summary>Solicitud de práctica: una pregunta opcionalmente con historial de conversación.</summary>
public sealed class PreguntarIaRequest
{
    public string Pregunta { get; set; } = string.Empty;

    /// <summary>Mensajes anteriores para dar contexto (opcional).</summary>
    public List<MensajeIaDto>? Historial { get; set; }
}

/// <summary>Mensaje de conversación: rol "user" o "assistant".</summary>
public sealed class MensajeIaDto
{
    public string Rol { get; set; } = "user";
    public string Contenido { get; set; } = string.Empty;
}
