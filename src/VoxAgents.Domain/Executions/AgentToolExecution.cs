namespace VoxAgents.Domain.Executions;

/// <summary>
/// Desfecho de uma chamada de ferramenta.
///
/// <see cref="Denied"/> é distinto de <see cref="Failed"/>: recusa por permissão
/// é sinal de segurança, erro de execução é defeito. O modelo também precisa
/// dessa distinção — diante de <c>Denied</c> ele deve parar de insistir, não
/// tentar de novo.
/// </summary>
public enum ToolExecutionStatus
{
    Succeeded,
    Failed,
    Denied,
    NotFound,
    Truncated,
    TimedOut
}

/// <summary>
/// Registro auditado de uma chamada de ferramenta.
///
/// Gravado para <b>toda</b> chamada, inclusive as recusadas. Uma recusa que não
/// deixa rastro é uma tentativa de acesso indevido que ninguém vê.
/// </summary>
public sealed class AgentToolExecution
{
    public const int ToolNameMaxLength = 120;
    public const int PayloadMaxLength = 4000;

    private AgentToolExecution()
    {
        // Construtor para materialização pelo EF Core.
    }

    public long Id { get; private set; }

    public Guid ExecutionId { get; private set; }

    public Guid AgentId { get; private set; }

    public Guid DemandId { get; private set; }

    /// <summary>Passo que originou a chamada, quando houver.</summary>
    public long? StepId { get; private set; }

    public string ToolName { get; private set; } = string.Empty;

    /// <summary>Parâmetros recebidos, em JSON, truncados.</summary>
    public string? ParametersJson { get; private set; }

    public ToolExecutionStatus Status { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public int DurationMs { get; private set; }

    /// <summary>Resultado, truncado. Nunca o conteúdo integral de um arquivo.</summary>
    public string? ResultPreview { get; private set; }

    public bool ResultTruncated { get; private set; }

    /// <summary>Mensagem de erro ou motivo da recusa.</summary>
    public string? Message { get; private set; }

    /// <summary>True se a ferramenta altera estado fora da plataforma.</summary>
    public bool IsWriteOperation { get; private set; }

    public static AgentToolExecution Create(
        Guid executionId,
        Guid agentId,
        Guid demandId,
        string toolName,
        ToolExecutionStatus status,
        DateTimeOffset occurredAt,
        int durationMs,
        bool isWriteOperation,
        long? stepId = null,
        string? parametersJson = null,
        string? resultPreview = null,
        string? message = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);

        if (toolName.Length > ToolNameMaxLength)
        {
            throw new ArgumentException(
                $"ToolName excede {ToolNameMaxLength} caracteres.", nameof(toolName));
        }

        var truncated = resultPreview is not null && resultPreview.Length > PayloadMaxLength;

        return new AgentToolExecution
        {
            ExecutionId = executionId,
            AgentId = agentId,
            DemandId = demandId,
            StepId = stepId,
            ToolName = toolName.Trim(),
            ParametersJson = Clip(parametersJson),
            Status = status,
            OccurredAt = occurredAt.ToUniversalTime(),
            DurationMs = durationMs,
            ResultPreview = Clip(resultPreview),
            ResultTruncated = truncated || status == ToolExecutionStatus.Truncated,
            Message = Clip(message),
            IsWriteOperation = isWriteOperation
        };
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
