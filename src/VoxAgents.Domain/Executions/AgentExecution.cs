using VoxAgents.Domain.Abstractions;

namespace VoxAgents.Domain.Executions;

/// <summary>Situação de uma execução de agente.</summary>
public enum ExecutionStatus
{
    Pending,
    Running,
    Paused,
    Completed,
    Failed,
    Cancelled,

    /// <summary>Parada por limite de tokens, chamadas ou custo (ADR-013).</summary>
    BudgetExceeded,

    TimedOut
}

/// <summary>Natureza de um passo dentro de uma execução.</summary>
public enum ExecutionStepKind
{
    Plan,
    ToolCall,
    Analysis,
    Decision,
    Replan
}

/// <summary>
/// Uma passagem do ciclo do agente sobre uma demanda.
///
/// O estado vive aqui, no banco, não na memória nem no histórico de conversa com
/// o modelo (ADR-005). É isso que permite matar o Worker no meio de uma análise e
/// retomá-la do último checkpoint.
/// </summary>
public sealed class AgentExecution
{
    public const int ObjectiveMaxLength = 8000;
    public const int FailureReasonMaxLength = 4000;

    private readonly List<AgentExecutionStep> _steps = [];

    private AgentExecution()
    {
        // Construtor para materialização pelo EF Core.
    }

    public Guid Id { get; private set; }

    public Guid DemandId { get; private set; }

    public Guid AgentId { get; private set; }

    public ExecutionStatus Status { get; private set; }

    /// <summary>Objetivo desta execução, em texto.</summary>
    public string Objective { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    /// <summary>
    /// Último sinal de vida. Uma execução em <see cref="ExecutionStatus.Running"/>
    /// sem heartbeat recente é candidata a retomada: foi interrompida sem
    /// conseguir registrar a própria falha.
    /// </summary>
    public DateTimeOffset? LastHeartbeatAt { get; private set; }

    public DateTimeOffset? CancellationRequestedAt { get; private set; }

    public int IterationCount { get; private set; }

    public int ModelCallCount { get; private set; }

    public long TotalInputTokens { get; private set; }

    public long TotalOutputTokens { get; private set; }

    /// <summary>Tokens lidos de cache, quando o provedor informar.</summary>
    public long TotalCachedInputTokens { get; private set; }

    public decimal TotalEstimatedCost { get; private set; }

    public string CostCurrency { get; private set; } = "USD";

    public string? FailureReason { get; private set; }

    /// <summary>
    /// Estado serializado para retomada. Opaco ao domínio de propósito: o formato
    /// é do motor, e versioná-lo aqui engessaria o motor.
    /// </summary>
    public string? CheckpointJson { get; private set; }

    public IReadOnlyCollection<AgentExecutionStep> Steps => _steps;

    /// <summary>
    /// Progresso declarado. Nulo quando não há base verificável para calculá-lo.
    ///
    /// ADR-020: nunca apresentar percentual fictício. Se o motor não sabe quantos
    /// passos faltam, o progresso é indeterminado, e a interface mostra isso.
    /// </summary>
    public decimal? DeclaredProgress { get; private set; }

    public static AgentExecution Create(
        Guid demandId,
        Guid agentId,
        string objective,
        DateTimeOffset createdAt,
        string costCurrency = "USD")
    {
        if (demandId == Guid.Empty)
        {
            throw new ArgumentException("DemandId é obrigatório.", nameof(demandId));
        }

        if (agentId == Guid.Empty)
        {
            throw new ArgumentException("AgentId é obrigatório.", nameof(agentId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(objective);

        return new AgentExecution
        {
            Id = Guid.CreateVersion7(),
            DemandId = demandId,
            AgentId = agentId,
            Status = ExecutionStatus.Pending,
            Objective = objective.Length <= ObjectiveMaxLength
                ? objective
                : objective[..ObjectiveMaxLength],
            CreatedAt = createdAt.ToUniversalTime(),
            CostCurrency = string.IsNullOrWhiteSpace(costCurrency)
                ? "USD"
                : costCurrency.Trim().ToUpperInvariant()
        };
    }

    /// <summary>
    /// Inicia ou retoma a execução.
    ///
    /// <see cref="ExecutionStatus.Running"/> é aceito de propósito: um processo
    /// derrubado no meio da execução deixa o registro exatamente nesse estado, e
    /// retomar dele é o caminho normal, não exceção. Recusar aqui faria a
    /// retomada após queda — a invariante 2 da arquitetura — ser impossível.
    ///
    /// Estados terminais continuam recusados: execução concluída, cancelada ou
    /// falha não se reabre.
    /// </summary>
    public void Start(DateTimeOffset at)
    {
        if (Status is not (ExecutionStatus.Pending or ExecutionStatus.Paused or ExecutionStatus.Running))
        {
            throw new InvalidExecutionStateException(Status, ExecutionStatus.Running);
        }

        Status = ExecutionStatus.Running;
        StartedAt ??= at.ToUniversalTime();
        LastHeartbeatAt = at.ToUniversalTime();
    }

    public void Heartbeat(DateTimeOffset at) => LastHeartbeatAt = at.ToUniversalTime();

    public void AddStep(AgentExecutionStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        if (step.ExecutionId != Id)
        {
            throw new ArgumentException("O passo pertence a outra execução.", nameof(step));
        }

        _steps.Add(step);
        IterationCount++;
    }

    /// <summary>Acumula o consumo de uma chamada ao modelo.</summary>
    public void RegisterModelCall(
        long inputTokens,
        long outputTokens,
        long cachedInputTokens,
        decimal estimatedCost)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(inputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(outputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(cachedInputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(estimatedCost);

        ModelCallCount++;
        TotalInputTokens += inputTokens;
        TotalOutputTokens += outputTokens;
        TotalCachedInputTokens += cachedInputTokens;
        TotalEstimatedCost += estimatedCost;
    }

    /// <summary>Grava o estado de retomada.</summary>
    public void SaveCheckpoint(string? checkpointJson, DateTimeOffset at)
    {
        CheckpointJson = checkpointJson;
        LastHeartbeatAt = at.ToUniversalTime();
    }

    /// <summary>
    /// Declara o progresso. Aceita nulo, que é o valor correto quando não há
    /// base para calcular.
    /// </summary>
    public void SetDeclaredProgress(decimal? progress)
    {
        if (progress is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(progress), progress, "O progresso declarado deve estar entre 0 e 1, ou ser nulo.");
        }

        DeclaredProgress = progress;
    }

    public void RequestCancellation(DateTimeOffset at) =>
        CancellationRequestedAt ??= at.ToUniversalTime();

    public void Pause(DateTimeOffset at) => Finish(ExecutionStatus.Paused, at, null);

    public void Complete(DateTimeOffset at) => Finish(ExecutionStatus.Completed, at, null);

    public void Fail(DateTimeOffset at, string reason) =>
        Finish(ExecutionStatus.Failed, at, reason);

    public void Cancel(DateTimeOffset at, string? reason = null) =>
        Finish(ExecutionStatus.Cancelled, at, reason);

    public void MarkBudgetExceeded(DateTimeOffset at, string reason) =>
        Finish(ExecutionStatus.BudgetExceeded, at, reason);

    public void MarkTimedOut(DateTimeOffset at, string reason) =>
        Finish(ExecutionStatus.TimedOut, at, reason);

    private void Finish(ExecutionStatus status, DateTimeOffset at, string? reason)
    {
        if (Status is ExecutionStatus.Completed or ExecutionStatus.Cancelled or ExecutionStatus.Failed
            or ExecutionStatus.BudgetExceeded or ExecutionStatus.TimedOut)
        {
            throw new InvalidExecutionStateException(Status, status);
        }

        Status = status;

        if (status != ExecutionStatus.Paused)
        {
            FinishedAt = at.ToUniversalTime();
        }

        if (reason is not null)
        {
            FailureReason = reason.Length <= FailureReasonMaxLength
                ? reason
                : reason[..FailureReasonMaxLength];
        }
    }
}

/// <summary>Transição de estado de execução não permitida.</summary>
public sealed class InvalidExecutionStateException(ExecutionStatus from, ExecutionStatus to)
    : DomainException($"Uma execução em '{from}' não pode passar para '{to}'.");
