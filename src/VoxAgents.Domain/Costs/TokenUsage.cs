using VoxAgents.Domain.Agents;

namespace VoxAgents.Domain.Costs;

/// <summary>
/// Consumo de uma única chamada ao modelo.
///
/// Uma linha por chamada, não um acumulado por demanda. O acumulado é derivável;
/// o detalhe, não. Sem o detalhe não é possível responder "qual passo custou
/// caro" nem calibrar preço por modelo.
///
/// <see cref="EstimatedCost"/> é calculado pela plataforma a partir da tabela de
/// preços vigente, e <see cref="PricingVersion"/> registra qual tabela foi usada:
/// preço de provedor muda, e um custo histórico recalculado com preço novo é um
/// número falso.
/// </summary>
public sealed class TokenUsage
{
    public const int ModelIdMaxLength = 120;
    public const int PricingVersionMaxLength = 40;

    private TokenUsage()
    {
        // Construtor para materialização pelo EF Core.
    }

    public long Id { get; private set; }

    public Guid ExecutionId { get; private set; }

    public Guid DemandId { get; private set; }

    public Guid AgentId { get; private set; }

    public AiProviderKind Provider { get; private set; }

    public string ModelId { get; private set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; private set; }

    public long InputTokens { get; private set; }

    public long OutputTokens { get; private set; }

    /// <summary>Tokens de entrada lidos de cache, quando o provedor informar.</summary>
    public long CachedInputTokens { get; private set; }

    /// <summary>Custo calculado pela plataforma.</summary>
    public decimal EstimatedCost { get; private set; }

    /// <summary>
    /// Custo efetivo informado pelo provedor, quando disponível. Normalmente nulo:
    /// a maioria dos provedores não devolve custo por chamada.
    /// </summary>
    public decimal? ActualCost { get; private set; }

    public string Currency { get; private set; } = "USD";

    /// <summary>Identificação da tabela de preços usada no cálculo.</summary>
    public string? PricingVersion { get; private set; }

    public int DurationMs { get; private set; }

    public static TokenUsage Create(
        Guid executionId,
        Guid demandId,
        Guid agentId,
        AiProviderKind provider,
        string modelId,
        long inputTokens,
        long outputTokens,
        decimal estimatedCost,
        DateTimeOffset occurredAt,
        int durationMs,
        long cachedInputTokens = 0,
        string currency = "USD",
        string? pricingVersion = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentOutOfRangeException.ThrowIfNegative(inputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(outputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(cachedInputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(estimatedCost);
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);

        if (modelId.Length > ModelIdMaxLength)
        {
            throw new ArgumentException($"ModelId excede {ModelIdMaxLength} caracteres.", nameof(modelId));
        }

        return new TokenUsage
        {
            ExecutionId = executionId,
            DemandId = demandId,
            AgentId = agentId,
            Provider = provider,
            ModelId = modelId.Trim(),
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            CachedInputTokens = cachedInputTokens,
            EstimatedCost = estimatedCost,
            OccurredAt = occurredAt.ToUniversalTime(),
            DurationMs = durationMs,
            Currency = string.IsNullOrWhiteSpace(currency) ? "USD" : currency.Trim().ToUpperInvariant(),
            PricingVersion = pricingVersion is { Length: > PricingVersionMaxLength }
                ? pricingVersion[..PricingVersionMaxLength]
                : pricingVersion
        };
    }

    /// <summary>Registra o custo efetivo, quando o provedor informar.</summary>
    public void RecordActualCost(decimal actualCost)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(actualCost);
        ActualCost = actualCost;
    }

    /// <summary>Total de tokens da chamada, para relatórios de consumo.</summary>
    public long TotalTokens => InputTokens + OutputTokens;
}
