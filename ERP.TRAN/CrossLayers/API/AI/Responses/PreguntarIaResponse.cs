namespace ERP.TRAN.CrossLayers.API.AI.Responses;

/// <summary>Respuesta del asistente junto con metadatos útiles para aprender costos.</summary>
public sealed class PreguntarIaResponse
{
    public string Respuesta { get; set; } = string.Empty;
    public string Modelo { get; set; } = string.Empty;
    public long? TokensEntrada { get; set; }
    public long? TokensSalida { get; set; }
}
