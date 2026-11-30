using VoxAgents.Application.Abstractions;
using VoxAgents.Application.Ai;
using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Auditing;
using VoxAgents.Domain.Costs;

namespace VoxAgents.UnitTests.Ai;

/// <summary>
/// Provedor falso, roteirizado.
///
/// Existe para que o motor seja testado sem rede e sem custo (critério de aceite
/// da Fase D). Um teste que chama o provedor real é um teste que falha quando a
/// internet oscila e cobra a cada execução.
/// </summary>
internal sealed class FakeAiProvider(AiProviderKind kind, params AiCompletion[] scripted) : IAiProvider
{
    private int _index;

    public AiProviderKind Kind { get; } = kind;

    public bool IsConfigured { get; set; } = true;

    /// <summary>Requisições recebidas, em ordem. Permite inspecionar a realimentação.</summary>
    public List<AiRequest> Requests { get; } = [];

    public int CallCount => Requests.Count;

    public Task<AiCompletion> CompleteAsync(
        AiRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);

        var completion = _index < scripted.Length
            ? scripted[_index]
            : scripted[^1];

        _index++;

        return Task.FromResult(completion);
    }

    internal static AiCompletion Success(string text, long input = 1000, long output = 200) => new()
    {
        Status = AiCompletionStatus.Succeeded,
        Text = text,
        ModelId = "claude-opus-5-5",
        Usage = new AiTokenUsage(input, output, 0, 0),
        Duration = TimeSpan.FromMilliseconds(250),
        StopReason = "end_turn"
    };

    internal static AiCompletion Refused(string category = "cyber") => new()
    {
        Status = AiCompletionStatus.Refused,
        ModelId = "claude-opus-5-5",
        Usage = new AiTokenUsage(1000, 0, 0, 0),
        Duration = TimeSpan.FromMilliseconds(120),
        StopReason = "refusal",
        RefusalCategory = category
    };

    internal static AiCompletion Truncated(string partialText) => new()
    {
        Status = AiCompletionStatus.Truncated,
        Text = partialText,
        ModelId = "claude-opus-5-5",
        Usage = new AiTokenUsage(1000, 4000, 0, 0),
        Duration = TimeSpan.FromMilliseconds(900),
        StopReason = "max_tokens"
    };

    internal static AiCompletion Failed(string reason) => new()
    {
        Status = AiCompletionStatus.Failed,
        ModelId = "claude-opus-5-5",
        Usage = AiTokenUsage.Empty,
        Duration = TimeSpan.FromMilliseconds(50),
        FailureReason = reason
    };
}

internal sealed class FakeProviderRegistry(params IAiProvider[] providers) : IAiProviderRegistry
{
    public IReadOnlyCollection<AiProviderKind> RegisteredKinds => [.. providers.Select(p => p.Kind)];

    public bool TryResolve(AiProviderKind kind, out IAiProvider provider)
    {
        var found = providers.FirstOrDefault(p => p.Kind == kind && p.IsConfigured);
        provider = found!;
        return found is not null;
    }

    public IAiProvider Resolve(AiProviderKind kind) =>
        providers.FirstOrDefault(p => p.Kind == kind)
        ?? throw new AiProviderUnavailableException(kind, "Não registrado no teste.");
}

/// <summary>
/// Gate de orçamento controlável.
///
/// Conta as consultas, o que permite verificar que o gate é consultado antes de
/// <b>cada</b> tentativa, e não só da primeira.
/// </summary>
internal sealed class FakeBudgetGate(bool allow = true, BudgetLimit limit = BudgetLimit.None)
    : IAiBudgetGate
{
    public int EvaluationCount { get; private set; }

    public List<BudgetEvaluation> Evaluations { get; } = [];

    /// <summary>Número de consultas após o qual o gate passa a negar.</summary>
    public int? DenyAfter { get; set; }

    public Task<BudgetDecision> EvaluateAsync(
        BudgetEvaluation evaluation, CancellationToken cancellationToken = default)
    {
        EvaluationCount++;
        Evaluations.Add(evaluation);

        var snapshot = new BudgetSnapshot(
            EvaluationCount - 1, 40, 0, 500_000, 0m, 10m, "USD");

        var deny = !allow || (DenyAfter is { } after && EvaluationCount > after);

        return Task.FromResult(deny
            ? BudgetDecision.Deny(
                limit == BudgetLimit.None ? BudgetLimit.Cost : limit,
                "Orçamento esgotado no teste.", snapshot)
            : BudgetDecision.Allow(snapshot));
    }
}

internal sealed class FakeModelPricing : IModelPricing
{
    public string Version => "teste";

    public string Currency => "USD";

    /// <summary>Preços redondos de propósito: facilitam conferir o cálculo na mão.</summary>
    public bool TryGetPrice(AiProviderKind provider, string modelId, out ModelPrice price)
    {
        price = new ModelPrice(10m, 100m, 1m);
        return true;
    }
}

internal sealed class FakeUsageWriter : IAiUsageWriter
{
    public List<TokenUsage> Recorded { get; } = [];

    public void Add(TokenUsage usage) => Recorded.Add(usage);
}

internal sealed class FakeAuditTrail : IAuditTrail
{
    public List<AuditLog> Entries { get; } = [];

    public Task RecordAsync(AuditLog entry, CancellationToken cancellationToken = default)
    {
        Entries.Add(entry);
        return Task.CompletedTask;
    }
}

/// <summary>Objeto de resposta estruturada usado nos testes.</summary>
internal sealed record ProbeAnswer(string Status, int Confidence);
