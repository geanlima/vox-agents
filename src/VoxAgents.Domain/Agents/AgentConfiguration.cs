namespace VoxAgents.Domain.Agents;

/// <summary>
/// Configuração operacional de um agente: instruções e limites.
///
/// Os limites existem no domínio, não apenas no motor, porque são regra de
/// negócio: um agente sem teto de iterações é um agente que pode gastar
/// indefinidamente (ADR-013).
/// </summary>
public sealed class AgentConfiguration
{
    public const int SystemInstructionsMaxLength = 40_000;
    public const int DefaultMaxIterationsPerExecution = 25;
    public const int DefaultMaxModelCallsPerDemand = 40;
    public const int DefaultMaxConcurrentAssignments = 1;

    private AgentConfiguration()
    {
        // Construtor para materialização pelo EF Core.
    }

    public Guid Id { get; private set; }

    public Guid AgentId { get; private set; }

    /// <summary>Instruções de sistema do agente. É a persona em texto.</summary>
    public string SystemInstructions { get; private set; } = string.Empty;

    /// <summary>Demandas que o agente pode conduzir ao mesmo tempo.</summary>
    public int MaxConcurrentAssignments { get; private set; } = DefaultMaxConcurrentAssignments;

    /// <summary>Teto de iterações de uma execução. Primeira defesa contra laço infinito.</summary>
    public int MaxIterationsPerExecution { get; private set; } = DefaultMaxIterationsPerExecution;

    /// <summary>Teto de chamadas ao modelo por demanda.</summary>
    public int MaxModelCallsPerDemand { get; private set; } = DefaultMaxModelCallsPerDemand;

    /// <summary>Teto de tokens por demanda. Nulo significa sem limite próprio, herdando o do projeto.</summary>
    public long? MaxTokensPerDemand { get; private set; }

    /// <summary>
    /// Teto financeiro por demanda, na moeda de <see cref="CostCurrency"/>.
    /// Verificado <b>antes</b> de cada chamada ao modelo.
    /// </summary>
    public decimal? MaxCostPerDemand { get; private set; }

    public string CostCurrency { get; private set; } = "USD";

    /// <summary>Timeout de uma execução inteira.</summary>
    public TimeSpan ExecutionTimeout { get; private set; } = TimeSpan.FromMinutes(30);

    /// <summary>Timeout de uma única chamada de ferramenta.</summary>
    public TimeSpan ToolTimeout { get; private set; } = TimeSpan.FromSeconds(60);

    public static AgentConfiguration Create(
        string systemInstructions,
        int? maxConcurrentAssignments = null,
        int? maxIterationsPerExecution = null,
        int? maxModelCallsPerDemand = null,
        long? maxTokensPerDemand = null,
        decimal? maxCostPerDemand = null,
        string costCurrency = "USD",
        TimeSpan? executionTimeout = null,
        TimeSpan? toolTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemInstructions);

        if (systemInstructions.Length > SystemInstructionsMaxLength)
        {
            throw new ArgumentException(
                $"SystemInstructions excede {SystemInstructionsMaxLength} caracteres.",
                nameof(systemInstructions));
        }

        EnsurePositive(maxConcurrentAssignments, nameof(maxConcurrentAssignments));
        EnsurePositive(maxIterationsPerExecution, nameof(maxIterationsPerExecution));
        EnsurePositive(maxModelCallsPerDemand, nameof(maxModelCallsPerDemand));

        if (maxTokensPerDemand is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxTokensPerDemand), "Deve ser maior que zero.");
        }

        if (maxCostPerDemand is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxCostPerDemand), "Deve ser maior que zero.");
        }

        if (executionTimeout is { } execTimeout && execTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(executionTimeout), "Deve ser positivo.");
        }

        if (toolTimeout is { } tTimeout && tTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(toolTimeout), "Deve ser positivo.");
        }

        return new AgentConfiguration
        {
            Id = Guid.CreateVersion7(),
            SystemInstructions = systemInstructions,
            MaxConcurrentAssignments = maxConcurrentAssignments ?? DefaultMaxConcurrentAssignments,
            MaxIterationsPerExecution = maxIterationsPerExecution ?? DefaultMaxIterationsPerExecution,
            MaxModelCallsPerDemand = maxModelCallsPerDemand ?? DefaultMaxModelCallsPerDemand,
            MaxTokensPerDemand = maxTokensPerDemand,
            MaxCostPerDemand = maxCostPerDemand,
            CostCurrency = string.IsNullOrWhiteSpace(costCurrency) ? "USD" : costCurrency.Trim().ToUpperInvariant(),
            ExecutionTimeout = executionTimeout ?? TimeSpan.FromMinutes(30),
            ToolTimeout = toolTimeout ?? TimeSpan.FromSeconds(60)
        };
    }

    public void UpdateInstructions(string systemInstructions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemInstructions);

        if (systemInstructions.Length > SystemInstructionsMaxLength)
        {
            throw new ArgumentException(
                $"SystemInstructions excede {SystemInstructionsMaxLength} caracteres.",
                nameof(systemInstructions));
        }

        SystemInstructions = systemInstructions;
    }

    private static void EnsurePositive(int? value, string paramName)
    {
        if (value is <= 0)
        {
            throw new ArgumentOutOfRangeException(paramName, "Deve ser maior que zero.");
        }
    }
}
