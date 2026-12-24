using ERP.DATA.Services.AIService;
using ERP.TRAN.CrossLayers.API.AI.Requests;
using ERP.TRAN.CrossLayers.API.Inventario.ProductoVariante.Enums;
using ERP.TRAN.CrossLayers.Core.Agreggates.Pos.Inventory.ProductsInventory;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Xunit;

namespace ERP.Tests.AI;

public class AsistenteIaServiceTests
{
    private static AsistenteIaService Crear(
        FakeChatClient fake,
        AiOptions? options = null,
        ErpAiTools? herramientas = null)
        => new(fake, Options.Create(options ?? DefaultOptions()), herramientas);

    private static AiOptions DefaultOptions() => new()
    {
        SystemPrompt = "Eres un asistente de pruebas.",
        ModelId = "modelo-test",
        Temperature = 0.2f,
        MaxHistorialMensajes = 20
    };

    private static ErpAiTools CrearHerramientas(string baseDatos, AiOptions options) =>
        new(TestDbContextFactory.InMemory(baseDatos), Options.Create(options));

    [Fact]
    public async Task PreguntarAsync_AgregaSystemPromptYLaPreguntaAlFinal()
    {
        var fake = new FakeChatClient();
        var sut = Crear(fake);

        await sut.PreguntarAsync(new PreguntarIaRequest { Pregunta = "¿Hola?" });

        Assert.Equal(2, fake.MensajesRecibidos.Count);
        Assert.Equal(ChatRole.System, fake.MensajesRecibidos[0].Role);
        Assert.Equal("Eres un asistente de pruebas.", fake.MensajesRecibidos[0].Text);
        Assert.Equal(ChatRole.User, fake.MensajesRecibidos[^1].Role);
        Assert.Equal("¿Hola?", fake.MensajesRecibidos[^1].Text);
    }

    [Fact]
    public async Task PreguntarAsync_MapeaRolesDelHistorial()
    {
        var fake = new FakeChatClient();
        var sut = Crear(fake);

        await sut.PreguntarAsync(new PreguntarIaRequest
        {
            Pregunta = "actual",
            Historial =
            [
                new() { Rol = "user", Contenido = "u" },
                new() { Rol = "assistant", Contenido = "a" },
                new() { Rol = "system", Contenido = "s" },
                new() { Rol = "desconocido", Contenido = "x" }
            ]
        });

        Assert.Equal(6, fake.MensajesRecibidos.Count);
        Assert.Equal(ChatRole.User, fake.MensajesRecibidos[1].Role);
        Assert.Equal(ChatRole.Assistant, fake.MensajesRecibidos[2].Role);
        Assert.Equal(ChatRole.System, fake.MensajesRecibidos[3].Role);
        Assert.Equal(ChatRole.User, fake.MensajesRecibidos[4].Role);
        Assert.Equal(ChatRole.User, fake.MensajesRecibidos[5].Role);
    }

    [Fact]
    public async Task PreguntarAsync_LimitaElHistorialALosUltimosMensajes()
    {
        var fake = new FakeChatClient();
        var sut = Crear(fake, new AiOptions
        {
            SystemPrompt = "sistema",
            ModelId = "modelo-test",
            MaxHistorialMensajes = 3
        });

        await sut.PreguntarAsync(new PreguntarIaRequest
        {
            Pregunta = "actual",
            Historial = Enumerable.Range(1, 5)
                .Select(i => new MensajeIaDto { Rol = "user", Contenido = $"m{i}" })
                .ToList()
        });

        // system prompt + m3, m4, m5 + pregunta actual
        Assert.Equal(5, fake.MensajesRecibidos.Count);
        Assert.Equal(
            new[] { "m3", "m4", "m5", "actual" },
            fake.MensajesRecibidos.Skip(1).Select(m => m.Text));
    }

    [Fact]
    public async Task PreguntarAsync_ConHistorialCero_NoEnviaHistorial()
    {
        var fake = new FakeChatClient();
        var sut = Crear(fake, new AiOptions
        {
            SystemPrompt = "sistema",
            ModelId = "modelo-test",
            MaxHistorialMensajes = 0
        });

        await sut.PreguntarAsync(new PreguntarIaRequest
        {
            Pregunta = "actual",
            Historial =
            [
                new() { Rol = "user", Contenido = "viejo" }
            ]
        });

        Assert.Equal(2, fake.MensajesRecibidos.Count);
        Assert.Equal("sistema", fake.MensajesRecibidos[0].Text);
        Assert.Equal("actual", fake.MensajesRecibidos[1].Text);
    }

    [Fact]
    public async Task PreguntarAsync_SinHistorial_NoFalla()
    {
        var fake = new FakeChatClient();
        var sut = Crear(fake);

        await sut.PreguntarAsync(new PreguntarIaRequest
        {
            Pregunta = "sin historial",
            Historial = null
        });

        Assert.Equal(2, fake.MensajesRecibidos.Count);
    }

    [Fact]
    public async Task PreguntarAsync_DevuelveTextoModeloYTokens()
    {
        var fake = new FakeChatClient
        {
            Respuesta = new ChatResponse(new ChatMessage(ChatRole.Assistant, "respuesta del modelo"))
            {
                ModelId = "modelo-x",
                Usage = new UsageDetails
                {
                    InputTokenCount = 12,
                    OutputTokenCount = 8
                }
            }
        };
        var sut = Crear(fake);

        var resultado = await sut.PreguntarAsync(new PreguntarIaRequest { Pregunta = "hola" });

        Assert.Equal("respuesta del modelo", resultado.Respuesta);
        Assert.Equal("modelo-x", resultado.Modelo);
        Assert.Equal(12L, resultado.TokensEntrada);
        Assert.Equal(8L, resultado.TokensSalida);
    }

    [Fact]
    public async Task PreguntarAsync_SinModeloEnLaRespuesta_UsaElModeloConfigurado()
    {
        var fake = new FakeChatClient
        {
            Respuesta = new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok"))
        };
        var sut = Crear(fake);

        var resultado = await sut.PreguntarAsync(new PreguntarIaRequest { Pregunta = "hola" });

        Assert.Equal("modelo-test", resultado.Modelo);
    }

    [Fact]
    public async Task PreguntarAsync_RespuestaSinMensajes_DevuelveTextoVacio()
    {
        var fake = new FakeChatClient
        {
            Respuesta = new ChatResponse(new List<ChatMessage>())
        };
        var sut = Crear(fake);

        var resultado = await sut.PreguntarAsync(new PreguntarIaRequest { Pregunta = "hola" });

        Assert.Equal(string.Empty, resultado.Respuesta);
    }

    [Fact]
    public async Task PreguntarAsync_PropagaModeloYTemperatureAlCliente()
    {
        var fake = new FakeChatClient();
        var sut = Crear(fake, new AiOptions
        {
            SystemPrompt = "sistema",
            ModelId = "modelo-configurado",
            Temperature = 0.7f,
            MaxHistorialMensajes = 20
        });

        await sut.PreguntarAsync(new PreguntarIaRequest { Pregunta = "hola" });

        Assert.NotNull(fake.OpcionesRecibidas);
        Assert.Equal("modelo-configurado", fake.OpcionesRecibidas!.ModelId);
        Assert.Equal(0.7f, fake.OpcionesRecibidas.Temperature);
    }

    [Fact]
    public async Task PreguntarAsync_PropagaElCancellationToken()
    {
        var fake = new FakeChatClient();
        var sut = Crear(fake);
        using var cts = new CancellationTokenSource();

        await sut.PreguntarAsync(new PreguntarIaRequest { Pregunta = "hola" }, cts.Token);

        Assert.Equal(cts.Token, fake.TokenRecibido);
        Assert.Equal(1, fake.Llamadas);
    }

    [Fact]
    public async Task PreguntarAsync_CuandoElClienteFalla_PropagaLaExcepcion()
    {
        var fake = new FakeChatClient
        {
            Excepcion = new InvalidOperationException("fallo simulado")
        };
        var sut = Crear(fake);

        var excepcion = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sut.PreguntarAsync(new PreguntarIaRequest { Pregunta = "hola" }));

        Assert.Equal("fallo simulado", excepcion.Message);
    }

    [Fact]
    public async Task PreguntarAsync_ConHerramientas_LasExponeAlModelo()
    {
        var opciones = DefaultOptions();
        var fake = new FakeChatClient();
        var sut = Crear(
            fake,
            opciones,
            CrearHerramientas(Guid.NewGuid().ToString(), opciones));

        await sut.PreguntarAsync(new PreguntarIaRequest { Pregunta = "¿cuánto stock hay?" });

        Assert.NotNull(fake.OpcionesRecibidas?.Tools);
        Assert.Equal(2, fake.OpcionesRecibidas!.Tools!.Count);

        var nombres = fake.OpcionesRecibidas.Tools
            .OfType<AIFunction>()
            .Select(f => f.Name)
            .ToList();

        Assert.Contains(ErpAiTools.ConsultarStock, nombres);
        Assert.Contains(ErpAiTools.VentasDelDia, nombres);
    }

    [Fact]
    public async Task PreguntarAsync_ConHerramientasDeshabilitadas_NoLasExponeNiLasEjecuta()
    {
        var opciones = DefaultOptions();
        opciones.HabilitarHerramientas = false;

        var fake = new FakeChatClient
        {
            Respuesta = new ChatResponse(new ChatMessage(
                ChatRole.Assistant,
                [
                    new FunctionCallContent(
                        "call-1",
                        ErpAiTools.ConsultarStock,
                        new Dictionary<string, object?> { ["sku"] = "SKU-1" })
                ]))
        };

        var sut = Crear(
            fake,
            opciones,
            CrearHerramientas(Guid.NewGuid().ToString(), opciones));

        var resultado = await sut.PreguntarAsync(new PreguntarIaRequest { Pregunta = "¿stock?" });

        Assert.Null(fake.OpcionesRecibidas?.Tools);
        Assert.Equal(1, fake.Llamadas);
        Assert.Equal(string.Empty, resultado.Respuesta);
    }

    [Fact]
    public async Task PreguntarAsync_CuandoElModeloPideUnaHerramienta_LaEjecutaYRespondeConElResultado()
    {
        var baseDatos = Guid.NewGuid().ToString();

        await using (var seed = TestDbContextFactory.InMemory(baseDatos).CreateDbContext())
        {
            var producto = new ProductoBase
            {
                Code = "POLO",
                Name = "Polo de prueba"
            };
            producto.Variantes.Add(new ProductoVariante
            {
                SKU = "POLO-1",
                Status = ProductoVarianteStatus.Active,
                IsActive = true
            });

            seed.ProductoBase.Add(producto);
            await seed.SaveChangesAsync();
        }

        var fake = new FakeChatClient();
        fake.Encolar(
            new ChatResponse(new ChatMessage(
                ChatRole.Assistant,
                [
                    new FunctionCallContent(
                        "call-1",
                        ErpAiTools.ConsultarStock,
                        new Dictionary<string, object?> { ["sku"] = "POLO-1" })
                ])),
            new ChatResponse(new ChatMessage(
                ChatRole.Assistant,
                "El SKU POLO-1 tiene 0 unidades disponibles.")));

        var opciones = DefaultOptions();
        var sut = Crear(
            fake,
            opciones,
            CrearHerramientas(baseDatos, opciones));

        var resultado = await sut.PreguntarAsync(
            new PreguntarIaRequest { Pregunta = "¿cuánto stock hay de POLO-1?" });

        Assert.Equal("El SKU POLO-1 tiene 0 unidades disponibles.", resultado.Respuesta);
        Assert.Equal(2, fake.Llamadas);

        // La segunda llamada al modelo debe incluir el resultado de la herramienta.
        var segundaLLamada = fake.MensajesPorLlamada[1];
        var mensajeHerramienta = Assert.Single(segundaLLamada.Where(m => m.Role == ChatRole.Tool));
        var resultadoHerramienta = Assert.Single(mensajeHerramienta.Contents.OfType<FunctionResultContent>());

        Assert.Contains("POLO-1", resultadoHerramienta.Result?.ToString());
    }
}
