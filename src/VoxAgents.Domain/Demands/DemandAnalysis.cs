namespace VoxAgents.Domain.Demands;

/// <summary>
/// Análise técnica produzida por um agente sobre uma demanda.
///
/// Uma demanda pode ter várias: cada nova informação ou reprovação pode gerar
/// uma análise nova, e a anterior permanece como registro histórico.
///
/// <see cref="InvestigationSummary"/> é obrigatório por decisão de produto:
/// análise sem investigação registrada é opinião, não análise
/// (especificação, item 12 — não inventar estimativas).
/// </summary>
public sealed class DemandAnalysis
{
    public const int SummaryMaxLength = 20_000;
    public const int InvestigationSummaryMaxLength = 4000;

    private DemandAnalysis()
    {
        // Construtor para materialização pelo EF Core.
    }

    public Guid Id { get; private set; }

    public Guid DemandId { get; private set; }

    /// <summary>Agente que produziu a análise.</summary>
    public Guid AgentId { get; private set; }

    /// <summary>Execução que produziu a análise, para rastrear ferramentas e custo.</summary>
    public Guid? ExecutionId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Texto da análise técnica.</summary>
    public string Summary { get; private set; } = string.Empty;

    /// <summary>
    /// O que foi efetivamente investigado: quantos arquivos pesquisados, quantos
    /// lidos, quais objetos encontrados. É a prova de que houve investigação.
    /// </summary>
    public string InvestigationSummary { get; private set; } = string.Empty;

    /// <summary>
    /// Objetos afetados, em JSON. Cada entrada deve citar um arquivo que existe
    /// no workspace; a validação ocorre na camada de aplicação, que tem acesso
    /// ao sistema de arquivos.
    /// </summary>
    public string AffectedObjectsJson { get; private set; } = "[]";

    public string DependenciesJson { get; private set; } = "[]";

    public string ImplementationStepsJson { get; private set; } = "[]";

    public string RisksJson { get; private set; } = "[]";

    public string AssumptionsJson { get; private set; } = "[]";

    public string BlockersJson { get; private set; } = "[]";

    public string OpenQuestionsJson { get; private set; } = "[]";

    /// <summary>
    /// Trechos de conteúdo lido que parecem instruções dirigidas ao modelo.
    /// Relatados como achado, nunca executados (ADR-012).
    /// </summary>
    public string SuspiciousContentJson { get; private set; } = "[]";

    public bool RequiresApproval { get; private set; }

    /// <summary>Estimativa associada. Uma análise tem no máximo uma.</summary>
    public DemandEstimate? Estimate { get; private set; }

    public static DemandAnalysis Create(
        Guid demandId,
        Guid agentId,
        string summary,
        string investigationSummary,
        DateTimeOffset createdAt,
        Guid? executionId = null,
        bool requiresApproval = true)
    {
        if (demandId == Guid.Empty)
        {
            throw new ArgumentException("DemandId é obrigatório.", nameof(demandId));
        }

        if (agentId == Guid.Empty)
        {
            throw new ArgumentException("AgentId é obrigatório.", nameof(agentId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        ArgumentException.ThrowIfNullOrWhiteSpace(investigationSummary);

        return new DemandAnalysis
        {
            Id = Guid.CreateVersion7(),
            DemandId = demandId,
            AgentId = agentId,
            ExecutionId = executionId,
            CreatedAt = createdAt.ToUniversalTime(),
            Summary = Clip(summary, SummaryMaxLength)!,
            InvestigationSummary = Clip(investigationSummary, InvestigationSummaryMaxLength)!,
            RequiresApproval = requiresApproval
        };
    }

    /// <summary>Define as listas estruturadas, já serializadas pela camada de aplicação.</summary>
    public void SetStructuredFindings(
        string affectedObjectsJson,
        string dependenciesJson,
        string implementationStepsJson,
        string risksJson,
        string assumptionsJson,
        string blockersJson,
        string openQuestionsJson,
        string suspiciousContentJson)
    {
        AffectedObjectsJson = NormalizeJsonArray(affectedObjectsJson);
        DependenciesJson = NormalizeJsonArray(dependenciesJson);
        ImplementationStepsJson = NormalizeJsonArray(implementationStepsJson);
        RisksJson = NormalizeJsonArray(risksJson);
        AssumptionsJson = NormalizeJsonArray(assumptionsJson);
        BlockersJson = NormalizeJsonArray(blockersJson);
        OpenQuestionsJson = NormalizeJsonArray(openQuestionsJson);
        SuspiciousContentJson = NormalizeJsonArray(suspiciousContentJson);
    }

    /// <summary>Associa a estimativa. Só uma por análise.</summary>
    public void SetEstimate(DemandEstimate estimate)
    {
        ArgumentNullException.ThrowIfNull(estimate);

        if (estimate.AnalysisId != Id)
        {
            throw new ArgumentException("A estimativa pertence a outra análise.", nameof(estimate));
        }

        Estimate = estimate;
    }

    private static string NormalizeJsonArray(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "[]" : value;

    private static string? Clip(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
