using System.Collections.Frozen;
using VoxAgents.Application.Ai;
using VoxAgents.Domain.Agents;

namespace VoxAgents.Infrastructure.Ai;

/// <summary>
/// Tabela de preços dos modelos, em dólar por milhão de tokens.
///
/// <b>Como manter:</b> preço de provedor muda. Ao atualizar um valor, atualize
/// também <see cref="Version"/>. Cada <c>TokenUsage</c> grava a versão usada no
/// cálculo, para que um custo histórico nunca seja reinterpretado com preço novo.
///
/// Modelo ausente da tabela não impede a chamada: o custo é registrado como zero
/// e isso fica visível no relatório. A alternativa — bloquear — faria um modelo
/// novo parar a plataforma por falta de uma linha de configuração.
/// </summary>
internal sealed class ModelPricingTable : IModelPricing
{
    /// <summary>Data de referência dos preços. Atualize junto com qualquer valor.</summary>
    public string Version => "2026-11-30";

    public string Currency => "USD";

    /// <summary>
    /// Preços da Anthropic verificados em 2026-11-30.
    ///
    /// Onde o preço de leitura de cache foi publicado, ele está aqui; nos demais
    /// casos é derivado como 10% do preço de entrada, que é a proporção padrão da
    /// Anthropic. Os derivados estão marcados no comentário de cada linha.
    /// </summary>
    private static readonly FrozenDictionary<string, ModelPrice> AnthropicPrices =
        new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase)
        {
            // Entrada, saída, leitura de cache.
            ["claude-opus-5-5"] = new(4.00m, 20.00m, 0.20m),
            ["claude-opus-5"] = new(5.00m, 25.00m, 0.20m),
            ["claude-opus-4-8"] = new(5.00m, 25.00m, 0.50m),      // cache derivado (10%)
            ["claude-opus-4-7"] = new(5.00m, 25.00m, 0.50m),      // cache derivado (10%)
            ["claude-opus-4-6"] = new(5.00m, 25.00m, 0.50m),      // cache derivado (10%)
            ["claude-sonnet-5-5"] = new(2.00m, 10.00m, 0.10m),
            ["claude-sonnet-5"] = new(2.00m, 10.00m, 0.20m),      // cache derivado (10%)
            ["claude-sonnet-4-6"] = new(3.00m, 15.00m, 0.30m),    // cache derivado (10%)
            ["claude-haiku-5-5"] = new(0.10m, 0.50m, 0.01m),      // cache derivado (10%)
            ["claude-haiku-4-5"] = new(1.00m, 5.00m, 0.10m),      // cache derivado (10%)
            ["claude-fable-5-2"] = new(8.00m, 40.00m, 0.20m),
            ["claude-fable-5-1"] = new(10.00m, 50.00m, 0.20m),
            ["claude-fable-5"] = new(10.00m, 50.00m, 1.00m)       // cache derivado (10%)
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Modelos locais custam zero em dinheiro. O custo deles é tempo de máquina,
    /// que não entra no orçamento financeiro — mas o consumo de tokens continua
    /// registrado, porque os limites de token valem igual.
    /// </summary>
    private static readonly ModelPrice FreePrice = new(0m, 0m, 0m);

    public bool TryGetPrice(AiProviderKind provider, string modelId, out ModelPrice price)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            price = FreePrice;
            return false;
        }

        switch (provider)
        {
            case AiProviderKind.Anthropic:
                // O `out` é declarado como não-anulável na porta, então o caminho
                // de falha precisa devolver um preço, não o default do dicionário
                // (que para um record class é null). Sem isso, um chamador que
                // ignorasse o booleano teria NullReferenceException em vez de
                // custo zero.
                if (AnthropicPrices.TryGetValue(modelId.Trim(), out var found))
                {
                    price = found;
                    return true;
                }

                price = FreePrice;
                return false;

            case AiProviderKind.Ollama:
            case AiProviderKind.LocalModel:
                price = FreePrice;
                return true;

            // OpenAI, Azure OpenAI e Gemini entram quando o adaptador
            // correspondente for escrito. Preencher preço de provedor que a
            // plataforma ainda não chama produziria uma tabela que ninguém
            // verifica e que envelhece sem ser notada.
            case AiProviderKind.OpenAI:
            case AiProviderKind.AzureOpenAI:
            case AiProviderKind.GoogleGemini:
            default:
                price = FreePrice;
                return false;
        }
    }
}
