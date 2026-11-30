using VoxAgents.Application.Ai;
using VoxAgents.Domain.Agents;
using VoxAgents.Infrastructure.Ai;

namespace VoxAgents.IntegrationTests.Ai;

/// <summary>
/// Tabela de preços. Não depende de banco nem de rede.
///
/// Testada diretamente porque preço errado produz orçamento errado, e orçamento
/// errado só aparece na fatura.
/// </summary>
public sealed class ModelPricingTableTests
{
    private static readonly ModelPricingTable Pricing = new();

    [Fact]
    public void Version_EstaDeclarada()
    {
        Pricing.Version.ShouldNotBeNullOrWhiteSpace();
        Pricing.Currency.ShouldBe("USD");
    }

    [Theory]
    [InlineData("claude-opus-5-5", 4.00, 20.00, 0.20)]
    [InlineData("claude-sonnet-5-5", 2.00, 10.00, 0.10)]
    [InlineData("claude-haiku-5-5", 0.10, 0.50, 0.01)]
    [InlineData("claude-fable-5-2", 8.00, 40.00, 0.20)]
    public void TryGetPrice_DevolveOsPrecosPublicados(
        string modelId, decimal entrada, decimal saida, decimal cache)
    {
        Pricing.TryGetPrice(AiProviderKind.Anthropic, modelId, out var price).ShouldBeTrue();

        price.InputPerMillion.ShouldBe(entrada);
        price.OutputPerMillion.ShouldBe(saida);
        price.CachedInputPerMillion.ShouldBe(cache);
    }

    [Fact]
    public void TryGetPrice_EInsensivelAMaiusculas()
    {
        Pricing.TryGetPrice(AiProviderKind.Anthropic, "CLAUDE-OPUS-5-5", out var price).ShouldBeTrue();
        price.InputPerMillion.ShouldBe(4.00m);
    }

    [Fact]
    public void Opus_EQuarentaVezesMaisCaroQueHaiku_NaEntrada()
    {
        // É esta diferença que torna a estratégia multimodelo economicamente
        // relevante, e não cosmética (ADR-018).
        Pricing.TryGetPrice(AiProviderKind.Anthropic, "claude-opus-5-5", out var opus).ShouldBeTrue();
        Pricing.TryGetPrice(AiProviderKind.Anthropic, "claude-haiku-5-5", out var haiku).ShouldBeTrue();

        (opus.InputPerMillion / haiku.InputPerMillion).ShouldBe(40m);
    }

    [Fact]
    public void TryGetPrice_ModeloDesconhecido_DevolveFalsoSemLancar()
    {
        // Modelo novo não deve parar a plataforma por falta de uma linha de
        // configuração. O custo fica zero e isso aparece no relatório.
        Pricing.TryGetPrice(AiProviderKind.Anthropic, "claude-modelo-inexistente", out var price)
            .ShouldBeFalse();

        price.InputPerMillion.ShouldBe(0m);
    }

    [Theory]
    [InlineData(AiProviderKind.Ollama)]
    [InlineData(AiProviderKind.LocalModel)]
    public void TryGetPrice_ModeloLocal_CustaZero(AiProviderKind provider)
    {
        Pricing.TryGetPrice(provider, "qualquer-modelo", out var price).ShouldBeTrue();

        price.InputPerMillion.ShouldBe(0m);
        price.OutputPerMillion.ShouldBe(0m);
    }

    [Theory]
    [InlineData(AiProviderKind.OpenAI)]
    [InlineData(AiProviderKind.AzureOpenAI)]
    [InlineData(AiProviderKind.GoogleGemini)]
    public void TryGetPrice_ProvedorSemAdaptador_NaoTemPreco(AiProviderKind provider)
    {
        // Preencher preço de provedor que a plataforma ainda não chama produziria
        // uma tabela que ninguém verifica e que envelhece sem ser notada.
        Pricing.TryGetPrice(provider, "gpt-qualquer", out _).ShouldBeFalse();
    }

    [Fact]
    public void Calculate_CobraCacheSeparadoDaEntrada()
    {
        Pricing.TryGetPrice(AiProviderKind.Anthropic, "claude-opus-5-5", out var price).ShouldBeTrue();

        // 1M de entrada a $4, 1M de saída a $20, 1M de cache a $0,20.
        var custo = price.Calculate(new AiTokenUsage(1_000_000, 1_000_000, 1_000_000, 0));

        custo.ShouldBe(24.20m);
    }

    [Fact]
    public void Calculate_ConsumoVazio_CustaZero()
    {
        Pricing.TryGetPrice(AiProviderKind.Anthropic, "claude-opus-5-5", out var price).ShouldBeTrue();

        price.Calculate(AiTokenUsage.Empty).ShouldBe(0m);
    }
}
