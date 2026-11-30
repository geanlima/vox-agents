using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VoxAgents.Application.Ai;
using VoxAgents.Domain.Agents;
using VoxAgents.Infrastructure.Ai;

namespace VoxAgents.IntegrationTests.Ai;

/// <summary>
/// Adaptador da Anthropic e seu registro.
///
/// Os testes de configuração não tocam a rede. O smoke test, que toca, é
/// reportado como <b>ignorado</b> quando não há chave — nunca como aprovado.
/// </summary>
public sealed class AnthropicProviderTests
{
    private const string KeyEnvironmentVariable = "ANTHROPIC_API_KEY";

    private static AnthropicAiProvider CreateProvider(string? apiKey) =>
        new(Options.Create(new AnthropicOptions
        {
            ApiKey = apiKey,
            DefaultModelId = "claude-opus-5-5",
            Timeout = TimeSpan.FromMinutes(2),
            MaxRetries = 0
        }),
        NullLogger<AnthropicAiProvider>.Instance);

    // --- Configuração ------------------------------------------------------

    [Fact]
    public void Provider_SemChave_FicaRegistradoMasNaoConfigurado()
    {
        // A ausência de chave é um estado válido: a plataforma sobe e reporta.
        using var provider = CreateProvider(apiKey: null);

        provider.Kind.ShouldBe(AiProviderKind.Anthropic);
        provider.IsConfigured.ShouldBeFalse();
    }

    [Fact]
    public async Task Provider_SemChave_FalhaComComandoAExecutar()
    {
        using var provider = CreateProvider(apiKey: null);

        var ex = await Should.ThrowAsync<AiProviderUnavailableException>(
            () => provider.CompleteAsync(new AiRequest
            {
                ModelId = "claude-opus-5-5",
                SystemInstructions = "x",
                Messages = [new AiMessage(AiRole.User, "x")],
                MaxOutputTokens = 16
            }, TestContext.Current.CancellationToken));

        // Falha alta e clara: a mensagem diz exatamente o que fazer.
        ex.Message.ShouldContain("dotnet user-secrets set");
        ex.Message.ShouldContain(AnthropicOptions.SectionName);

        // E não repete o valor de nenhuma credencial.
        ex.Message.ShouldNotContain("sk-ant");
    }

    [Fact]
    public void Validator_AceitaConfiguracaoSemChave()
    {
        var validator = new AnthropicOptionsValidator();

        var result = validator.Validate(null, new AnthropicOptions { ApiKey = null });

        result.Succeeded.ShouldBeTrue(
            "Provedor sem credencial é estado válido, não erro de configuração.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validator_RecusaModeloPadraoVazio(string modelId)
    {
        var validator = new AnthropicOptionsValidator();

        var result = validator.Validate(null, new AnthropicOptions { DefaultModelId = modelId });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldNotBeNull();
        result.FailureMessage.ShouldContain("DefaultModelId");
        result.FailureMessage.ShouldContain("claude-opus-5-5");
    }

    [Fact]
    public void Validator_RecusaTimeoutForaDaFaixa_ExplicandoOPorque()
    {
        var validator = new AnthropicOptionsValidator();

        var result = validator.Validate(null, new AnthropicOptions
        {
            Timeout = TimeSpan.FromSeconds(1)
        });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldNotBeNull();
        result.FailureMessage.ShouldContain("Timeout");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void Validator_RecusaMaxRetriesForaDaFaixa(int retries)
    {
        var validator = new AnthropicOptionsValidator();

        var result = validator.Validate(null, new AnthropicOptions { MaxRetries = retries });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldNotBeNull();
        result.FailureMessage.ShouldContain("MaxRetries");
    }

    // --- Registro ----------------------------------------------------------

    [Fact]
    public void Registry_ProvedorNaoConfigurado_NaoResolve()
    {
        using var provider = CreateProvider(apiKey: null);
        var registry = new AiProviderRegistry([provider]);

        registry.RegisteredKinds.ShouldContain(AiProviderKind.Anthropic);
        registry.TryResolve(AiProviderKind.Anthropic, out _).ShouldBeFalse();

        var ex = Should.Throw<AiProviderUnavailableException>(
            () => registry.Resolve(AiProviderKind.Anthropic));

        ex.Message.ShouldContain("não está configurado");
    }

    [Fact]
    public void Registry_ProvedorAusente_ListaOsRegistrados()
    {
        using var provider = CreateProvider(apiKey: null);
        var registry = new AiProviderRegistry([provider]);

        var ex = Should.Throw<AiProviderUnavailableException>(
            () => registry.Resolve(AiProviderKind.GoogleGemini));

        ex.Kind.ShouldBe(AiProviderKind.GoogleGemini);
        ex.Message.ShouldContain("Anthropic");
    }

    [Fact]
    public void Registry_DoisProvedoresDoMesmoTipo_FalhaNaConstrucao()
    {
        // Registro ambíguo resolveria para um dos dois sem dizer qual.
        using var a = CreateProvider("chave-de-teste-a");
        using var b = CreateProvider("chave-de-teste-b");

        var ex = Should.Throw<InvalidOperationException>(() => new AiProviderRegistry([a, b]));

        ex.Message.ShouldContain("Anthropic");
        ex.Message.ShouldContain("única implementação");
    }

    // --- Smoke test real --------------------------------------------------

    [Fact]
    public async Task SmokeTest_ChamadaRealComSaidaEstruturada()
    {
        var apiKey = Environment.GetEnvironmentVariable(KeyEnvironmentVariable);

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            Assert.Skip(
                $"""
                {KeyEnvironmentVariable} não definida: nenhuma chamada real ao provedor foi feita.

                Este teste NÃO foi executado e NÃO está aprovado.

                Para executá-lo:
                  $env:{KeyEnvironmentVariable} = "<sua chave>"
                  dotnet test --project tests/VoxAgents.IntegrationTests

                A chamada consome tokens e é cobrada.
                """);
        }

        using var provider = CreateProvider(apiKey);
        provider.IsConfigured.ShouldBeTrue();

        var completion = await provider.CompleteAsync(new AiRequest
        {
            ModelId = "claude-haiku-5-5",
            SystemInstructions =
                "Você responde apenas com o JSON pedido, sem texto antes nem depois.",
            Messages = [new AiMessage(AiRole.User, "Responda com status \"ok\" e confidence 100.")],
            MaxOutputTokens = 256,
            ResponseSchema = new AiJsonSchema("probe", """
                {
                  "type": "object",
                  "properties": {
                    "status": { "type": "string" },
                    "confidence": { "type": "integer" }
                  },
                  "required": ["status", "confidence"],
                  "additionalProperties": false
                }
                """)
        }, TestContext.Current.CancellationToken);

        // O modelo mais barato é usado de propósito: o smoke test verifica a
        // integração, não a qualidade do raciocínio.
        completion.Status.ShouldBe(AiCompletionStatus.Succeeded);
        completion.Text.ShouldNotBeNullOrWhiteSpace();
        completion.Text.ShouldContain("status");
        completion.Usage.InputTokens.ShouldBeGreaterThan(0);
        completion.Usage.OutputTokens.ShouldBeGreaterThan(0);
        completion.Duration.ShouldBeGreaterThan(TimeSpan.Zero);
    }
}
