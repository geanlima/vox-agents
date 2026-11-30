namespace VoxAgents.Domain.Executions;

/// <summary>
/// Um passo dentro de uma execução: planejar, chamar ferramenta, analisar o
/// resultado, decidir.
///
/// É a tabela de maior volume prevista na plataforma. Por isso a chave é
/// <see cref="long"/> e o conteúdo é truncado: guardar o resultado integral de
/// cada leitura de arquivo encheria o banco sem ganho de rastreabilidade.
/// </summary>
public sealed class AgentExecutionStep
{
    public const int PayloadMaxLength = 8000;

    private AgentExecutionStep()
    {
        // Construtor para materialização pelo EF Core.
    }

    public long Id { get; private set; }

    public Guid ExecutionId { get; private set; }

    /// <summary>Posição do passo na execução, começando em 1.</summary>
    public int Sequence { get; private set; }

    public ExecutionStepKind Kind { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    public bool Succeeded { get; private set; }

    /// <summary>Entrada do passo, truncada.</summary>
    public string? InputPreview { get; private set; }

    /// <summary>Saída do passo, truncada.</summary>
    public string? OutputPreview { get; private set; }

    public bool PayloadTruncated { get; private set; }

    public long InputTokens { get; private set; }

    public long OutputTokens { get; private set; }

    public decimal EstimatedCost { get; private set; }

    public string? FailureReason { get; private set; }

    public static AgentExecutionStep Create(
        Guid executionId,
        int sequence,
        ExecutionStepKind kind,
        DateTimeOffset startedAt,
        string? inputPreview = null)
    {
        if (executionId == Guid.Empty)
        {
            throw new ArgumentException("ExecutionId é obrigatório.", nameof(executionId));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1);

        var truncated = inputPreview is not null && inputPreview.Length > PayloadMaxLength;

        return new AgentExecutionStep
        {
            ExecutionId = executionId,
            Sequence = sequence,
            Kind = kind,
            StartedAt = startedAt.ToUniversalTime(),
            InputPreview = Clip(inputPreview),
            PayloadTruncated = truncated
        };
    }

    public void CompleteSuccess(
        DateTimeOffset finishedAt,
        string? outputPreview,
        long inputTokens = 0,
        long outputTokens = 0,
        decimal estimatedCost = 0m)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(inputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(outputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(estimatedCost);

        if (outputPreview is not null && outputPreview.Length > PayloadMaxLength)
        {
            PayloadTruncated = true;
        }

        FinishedAt = finishedAt.ToUniversalTime();
        Succeeded = true;
        OutputPreview = Clip(outputPreview);
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        EstimatedCost = estimatedCost;
    }

    public void CompleteFailure(DateTimeOffset finishedAt, string failureReason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureReason);

        FinishedAt = finishedAt.ToUniversalTime();
        Succeeded = false;
        FailureReason = Clip(failureReason);
    }

    private static string? Clip(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Length <= PayloadMaxLength ? value : value[..PayloadMaxLength];
    }
}
