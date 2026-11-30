namespace VoxAgents.Domain.Demands;

/// <summary>
/// Estimativa de uma análise.
///
/// Usa intervalos, não valores pontuais (ADR-019). "240 minutos" sugere uma
/// precisão que a investigação não sustenta; "180 a 300 minutos" diz a verdade
/// sobre o que se sabe. A confiança é um enum pelo mesmo motivo: "75%" é um
/// número inventado.
///
/// Os campos de tempo real são preenchidos depois, pela execução, e separam
/// processamento efetivo de tempo decorrido: uma demanda pode passar dias
/// aguardando aprovação sem consumir um segundo de agente.
/// </summary>
public sealed class DemandEstimate
{
    private DemandEstimate()
    {
        // Construtor para materialização pelo EF Core.
    }

    public Guid Id { get; private set; }

    public Guid AnalysisId { get; private set; }

    public Guid DemandId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DemandComplexity Complexity { get; private set; }

    /// <summary>Esforço equivalente de um desenvolvedor humano, limite inferior.</summary>
    public int HumanEffortMinutesMin { get; private set; }

    public int HumanEffortMinutesMax { get; private set; }

    /// <summary>Tempo previsto de execução do agente, limite inferior.</summary>
    public int EstimatedAgentMinutesMin { get; private set; }

    public int EstimatedAgentMinutesMax { get; private set; }

    public EstimateConfidence ConfidenceLevel { get; private set; }

    /// <summary>Tempo de processamento efetivo do agente. Preenchido ao fim da execução.</summary>
    public int? ActualAgentMinutes { get; private set; }

    /// <summary>Tempo parado aguardando decisão humana. Não é tempo de trabalho.</summary>
    public int? MinutesAwaitingApproval { get; private set; }

    /// <summary>Tempo parado aguardando dependência externa. Não é tempo de trabalho.</summary>
    public int? MinutesAwaitingDependencies { get; private set; }

    /// <summary>
    /// Desvio do esforço humano real em relação ao intervalo estimado, quando
    /// informado pelo gestor. Alimenta a calibração da Sprint 04.
    /// </summary>
    public int? ReportedHumanEffortMinutes { get; private set; }

    public static DemandEstimate Create(
        Guid analysisId,
        Guid demandId,
        DemandComplexity complexity,
        int humanEffortMinutesMin,
        int humanEffortMinutesMax,
        int estimatedAgentMinutesMin,
        int estimatedAgentMinutesMax,
        EstimateConfidence confidenceLevel,
        DateTimeOffset createdAt)
    {
        if (analysisId == Guid.Empty)
        {
            throw new ArgumentException("AnalysisId é obrigatório.", nameof(analysisId));
        }

        if (demandId == Guid.Empty)
        {
            throw new ArgumentException("DemandId é obrigatório.", nameof(demandId));
        }

        if (complexity == DemandComplexity.Unknown)
        {
            throw new ArgumentException(
                "Uma estimativa não pode declarar complexidade 'Unknown': " +
                "se a complexidade é desconhecida, a investigação não foi suficiente para estimar.",
                nameof(complexity));
        }

        ValidateRange(humanEffortMinutesMin, humanEffortMinutesMax, "esforço humano");
        ValidateRange(estimatedAgentMinutesMin, estimatedAgentMinutesMax, "execução do agente");

        return new DemandEstimate
        {
            Id = Guid.CreateVersion7(),
            AnalysisId = analysisId,
            DemandId = demandId,
            Complexity = complexity,
            HumanEffortMinutesMin = humanEffortMinutesMin,
            HumanEffortMinutesMax = humanEffortMinutesMax,
            EstimatedAgentMinutesMin = estimatedAgentMinutesMin,
            EstimatedAgentMinutesMax = estimatedAgentMinutesMax,
            ConfidenceLevel = confidenceLevel,
            CreatedAt = createdAt.ToUniversalTime()
        };
    }

    /// <summary>Registra os tempos reais medidos ao fim da execução.</summary>
    public void RecordActualTimes(
        int actualAgentMinutes,
        int? minutesAwaitingApproval = null,
        int? minutesAwaitingDependencies = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(actualAgentMinutes);

        if (minutesAwaitingApproval is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minutesAwaitingApproval));
        }

        if (minutesAwaitingDependencies is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minutesAwaitingDependencies));
        }

        ActualAgentMinutes = actualAgentMinutes;
        MinutesAwaitingApproval = minutesAwaitingApproval;
        MinutesAwaitingDependencies = minutesAwaitingDependencies;
    }

    /// <summary>Esforço humano real informado pelo gestor, para calibração.</summary>
    public void RecordReportedHumanEffort(int minutes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minutes);
        ReportedHumanEffortMinutes = minutes;
    }

    /// <summary>True se o tempo real do agente caiu dentro do intervalo estimado.</summary>
    public bool? AgentTimeWithinEstimate => ActualAgentMinutes is null
        ? null
        : ActualAgentMinutes >= EstimatedAgentMinutesMin
          && ActualAgentMinutes <= EstimatedAgentMinutesMax;

    private static void ValidateRange(int min, int max, string label)
    {
        if (min <= 0)
        {
            throw new ArgumentException(
                $"O limite inferior do intervalo de {label} deve ser maior que zero.", nameof(min));
        }

        if (max < min)
        {
            throw new ArgumentException(
                $"O limite superior do intervalo de {label} ({max}) não pode ser menor que o inferior ({min}).",
                nameof(max));
        }
    }
}
