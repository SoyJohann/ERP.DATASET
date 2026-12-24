using ERP.DATA.Services.AIService;
using ERP.TRAN.CrossLayers.API.AI;
using ERP.TRAN.CrossLayers.API.AI.Requests;

namespace ERP.DATASET.Api;

/// <summary>
/// Endpoints HTTP de práctica para Microsoft.Extensions.AI.
/// La lógica vive en <see cref="AsistenteIaService"/>; aquí solo se traduce HTTP -> servicio.
/// Quedan protegidos por la política fallback de autenticación.
/// </summary>
public static class IaApiExtensions
{
    public static WebApplication MapIaApi(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/ai")
            .RequireAuthorization()
            .WithTags("IA - Práctica");

        // POST /api/v1/ai/chat
        group.MapPost("/chat", async (
                PreguntarIaRequest request,
                AsistenteIaService asistente,
                CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(request.Pregunta))
                    return Results.BadRequest(new { error = "La pregunta es obligatoria." });

                var respuesta = await asistente.PreguntarAsync(request, cancellationToken);
                return Results.Ok(respuesta);
            })
            .DisableAntiforgery()
            .WithName("ChatIa");

        return app;
    }
}
