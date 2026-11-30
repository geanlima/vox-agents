using VoxAgents.Domain.Agents;

namespace VoxAgents.Application.Ai;

/// <summary>
/// Preço de um modelo, por milhão de tokens.
///
/// <see cref="CachedInputPerMillion"/> existe separado porque leitura de cache é
/// cobrada a uma fração do preço de entrada. Tratar token de cache como token de
/// entrada comum superestima o custo e faz o gate de orçamento bloquear execuções
/// que caberiam no limite.
/// </summary>
public sealed record ModelPrice(
    decimal InputPerMillion,
    decimal OutputPerMillion,
    decimal CachedInputPerMillion)
{
    /// <summary>Custo de um consumo, na moeda da tabela.</summary>
    public decimal Calculate(AiTokenUsage usage)
    {
        ArgumentNullException.ThrowIfNull(usage);

        return (usage.InputTokens * InputPerMillion
                + usage.OutputTokens * OutputPerMillion
                + usage.CachedInputTokens * CachedInputPerMillion) / 1_000_000m;
    }
}

/// <summary>
/// Tabela de preços dos modelos.
///
/// <see cref="Version"/> é gravado em cada <c>TokenUsage</c>: preço de provedor
/// muda, e um custo histórico recalculado com preço novo é um número falso.
/// </summary>
public interface IModelPricing
{
    /// <summary>Identificação da tabela vigente, por exemplo "2026-11-30".</summary>
    string Version { get; }

    string Currency { get; }

    bool TryGetPrice(AiProviderKind provider, string modelId, out ModelPrice price);
}

/// <summary>
/// Consumo acumulado de uma demanda, com os tetos aplicáveis.
///
/// Tetos nulos significam ausência de limite naquela dimensão, e os campos
/// restantes são nulos pelo mesmo motivo — não zero (ADR-022).
/// </summary>
public sealed record BudgetSnapshot(
    int ModelCalls,
    int MaxModelCalls,
    long TokensUsed,
    long? MaxTokens,
    decimal CostUsed,
    decimal? MaxCost,
    string Currency)
{
    public int RemainingCalls => Math.Max(0, MaxModelCalls - ModelCalls);

    public long? RemainingTokens => MaxTokens is { } max ? Math.Max(0, max - TokensUsed) : null;

    public decimal? RemainingCost => MaxCost is { } max ? Math.Max(0m, max - CostUsed) : null;
}

/// <summary>Dimensão do orçamento que foi excedida.</summary>
public enum BudgetLimit
{
    None,
    ModelCalls,
    Tokens,
    Cost
}

/// <summary>
/// Decisão do gate de orçamento.
///
/// <see cref="Allowed"/> falso significa que a chamada <b>não deve ser feita</b>.
/// A verificação acontece antes de enviar qualquer coisa ao provedor (ADR-013):
/// controle de custo reativo não é controle, é relatório.
/// </summary>
public sealed record BudgetDecision(
    bool Allowed,
    BudgetLimit ExceededLimit,
    string? DenialReason,
    BudgetSnapshot Snapshot)
{
    public static BudgetDecision Allow(BudgetSnapshot snapshot) =>
        new(true, BudgetLimit.None, null, snapshot);

    public static BudgetDecision Deny(BudgetLimit limit, string reason, BudgetSnapshot snapshot) =>
        new(false, limit, reason, snapshot);
}

/// <summary>Pedido de avaliação de orçamento, antes de uma chamada ao modelo.</summary>
public sealed record BudgetEvaluation
{
    public required Guid DemandId { get; init; }

    public required Guid AgentId { get; init; }

    public required AiProviderKind Provider { get; init; }

    public required string ModelId { get; init; }

    /// <summary>
    /// Estimativa de tokens de entrada desta chamada. Usada para projetar se a
    /// chamada caberia no teto antes de fazê-la.
    /// </summary>
    public required long EstimatedInputTokens { get; init; }

    public required int MaxOutputTokens { get; init; }
}

/// <summary>
/// Gate de orçamento. Verificado <b>antes</b> de cada chamada ao modelo.
/// </summary>
public interface IAiBudgetGate
{
    Task<BudgetDecision> EvaluateAsync(
        BudgetEvaluation evaluation, CancellationToken cancellationToken = default);
}

/// <summary>Leitura do consumo acumulado. Separada do gate para poder ser testada sozinha.</summary>
public interface IAiUsageReader
{
    /// <summary>Chamadas, tokens e custo já consumidos pela demanda.</summary>
    Task<(int ModelCalls, long Tokens, decimal Cost)> GetDemandUsageAsync(
        Guid demandId, CancellationToken cancellationToken = default);
}

/// <summary>Chamada bloqueada pelo gate de orçamento.</summary>
public sealed class AiBudgetExceededException(BudgetDecision decision)
    : Exception(decision.DenialReason ?? "Orçamento excedido.")
{
    public BudgetDecision Decision { get; } = decision;
}
