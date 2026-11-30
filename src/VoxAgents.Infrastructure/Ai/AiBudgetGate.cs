using Microsoft.EntityFrameworkCore;
using VoxAgents.Application.Ai;
using VoxAgents.Domain.Costs;
using VoxAgents.Infrastructure.Persistence;

namespace VoxAgents.Infrastructure.Ai;

/// <summary>
/// Consumo acumulado e gravação de consumo.
///
/// A soma é feita no banco, não em memória: o Worker pode ter várias execuções da
/// mesma demanda, e somar em memória leria um número desatualizado.
/// </summary>
internal sealed class AiUsageRepository(VoxAgentsDbContext dbContext)
    : IAiUsageReader, IAiUsageWriter
{
    public async Task<(int ModelCalls, long Tokens, decimal Cost)> GetDemandUsageAsync(
        Guid demandId, CancellationToken cancellationToken = default)
    {
        // Agregação no servidor. As linhas ainda não confirmadas desta unidade de
        // trabalho não contam: o gate avalia o que já foi efetivamente gasto.
        var result = await dbContext.TokenUsages
            .Where(u => u.DemandId == demandId)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Calls = g.Count(),
                Tokens = g.Sum(u => u.InputTokens + u.OutputTokens + u.CachedInputTokens),
                Cost = g.Sum(u => u.EstimatedCost)
            })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return result is null ? (0, 0L, 0m) : (result.Calls, result.Tokens, result.Cost);
    }

    public void Add(TokenUsage usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        dbContext.TokenUsages.Add(usage);
    }
}

/// <summary>
/// Gate de orçamento.
///
/// Verifica três dimensões, nesta ordem: número de chamadas ao modelo, tokens e
/// custo em dinheiro. A ordem importa pouco para o resultado, mas muito para a
/// mensagem: a primeira dimensão excedida é a que o relatório cita, e começar
/// pela mais simples de entender ajuda quem lê.
///
/// Os tetos vêm do agente e do projeto. Quando os dois definem um limite na mesma
/// dimensão, vale o <b>menor</b>: um teto de projeto não deve poder afrouxar o
/// teto de um agente, nem o contrário.
/// </summary>
internal sealed class AiBudgetGate(
    VoxAgentsDbContext dbContext,
    IAiUsageReader usageReader,
    IModelPricing pricing) : IAiBudgetGate
{
    public async Task<BudgetDecision> EvaluateAsync(
        BudgetEvaluation evaluation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(evaluation);

        var limits = await dbContext.Demands
            .Where(d => d.Id == evaluation.DemandId)
            .Select(d => new
            {
                ProjectMaxTokens = dbContext.Projects
                    .Where(p => p.Id == d.ProjectId)
                    .Select(p => p.MaxTokensPerDemand)
                    .FirstOrDefault(),
                ProjectMaxCost = dbContext.Projects
                    .Where(p => p.Id == d.ProjectId)
                    .Select(p => p.MaxCostPerDemand)
                    .FirstOrDefault()
            })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        var agentLimits = await dbContext.Agents
            .Where(a => a.Id == evaluation.AgentId)
            .Select(a => new
            {
                a.Configuration.MaxModelCallsPerDemand,
                a.Configuration.MaxTokensPerDemand,
                a.Configuration.MaxCostPerDemand,
                a.Configuration.CostCurrency
            })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (agentLimits is null)
        {
            // Agente inexistente: nega. Executar sem teto conhecido é pior que
            // não executar.
            var empty = new BudgetSnapshot(0, 0, 0, null, 0m, null, pricing.Currency);

            return BudgetDecision.Deny(
                BudgetLimit.ModelCalls,
                $"O agente {evaluation.AgentId} não foi encontrado; não há limites definidos para autorizar a chamada.",
                empty);
        }

        var maxTokens = Min(agentLimits.MaxTokensPerDemand, limits?.ProjectMaxTokens);
        var maxCost = Min(agentLimits.MaxCostPerDemand, limits?.ProjectMaxCost);

        var (calls, tokensUsed, costUsed) = await usageReader
            .GetDemandUsageAsync(evaluation.DemandId, cancellationToken)
            .ConfigureAwait(false);

        var snapshot = new BudgetSnapshot(
            calls,
            agentLimits.MaxModelCallsPerDemand,
            tokensUsed,
            maxTokens,
            costUsed,
            maxCost,
            agentLimits.CostCurrency);

        if (calls >= agentLimits.MaxModelCallsPerDemand)
        {
            return BudgetDecision.Deny(
                BudgetLimit.ModelCalls,
                $"A demanda já consumiu {calls} de {agentLimits.MaxModelCallsPerDemand} chamadas ao modelo permitidas.",
                snapshot);
        }

        // Projeção: tokens já gastos mais o pior caso desta chamada. Avaliar só o
        // consumido deixaria passar uma chamada que estoura o teto sozinha.
        var projectedTokens = tokensUsed + evaluation.EstimatedInputTokens + evaluation.MaxOutputTokens;

        if (maxTokens is { } tokenCeiling && projectedTokens > tokenCeiling)
        {
            return BudgetDecision.Deny(
                BudgetLimit.Tokens,
                $"A chamada projetaria {projectedTokens} tokens, acima do teto de {tokenCeiling} " +
                $"({tokensUsed} já consumidos, estimativa de {evaluation.EstimatedInputTokens} de entrada " +
                $"e até {evaluation.MaxOutputTokens} de saída).",
                snapshot);
        }

        if (maxCost is { } costCeiling)
        {
            var projectedCost = costUsed + ProjectCallCost(evaluation);

            if (projectedCost > costCeiling)
            {
                return BudgetDecision.Deny(
                    BudgetLimit.Cost,
                    $"A chamada projetaria {projectedCost:F6} {snapshot.Currency}, acima do teto de " +
                    $"{costCeiling:F6} ({costUsed:F6} já consumidos).",
                    snapshot);
            }
        }

        return BudgetDecision.Allow(snapshot);
    }

    /// <summary>
    /// Custo de pior caso desta chamada: entrada estimada mais a saída máxima
    /// permitida, sem desconto de cache. Subestimar aqui deixaria passar a chamada
    /// que estoura o teto, que é exatamente o que o gate existe para impedir.
    /// </summary>
    private decimal ProjectCallCost(BudgetEvaluation evaluation)
    {
        if (!pricing.TryGetPrice(evaluation.Provider, evaluation.ModelId, out var price))
        {
            return 0m;
        }

        return price.Calculate(new AiTokenUsage(
            evaluation.EstimatedInputTokens, evaluation.MaxOutputTokens, 0, 0));
    }

    private static long? Min(long? a, long? b) => (a, b) switch
    {
        (null, null) => null,
        (null, { } y) => y,
        ({ } x, null) => x,
        ({ } x, { } y) => Math.Min(x, y)
    };

    private static decimal? Min(decimal? a, decimal? b) => (a, b) switch
    {
        (null, null) => null,
        (null, { } y) => y,
        ({ } x, null) => x,
        ({ } x, { } y) => Math.Min(x, y)
    };
}
