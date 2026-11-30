namespace VoxAgents.Domain.Demands;

/// <summary>
/// Situação de uma demanda. Os 22 valores vêm da especificação do produto.
///
/// A ordem dos membros não tem significado: as transições válidas são declaradas
/// em <see cref="DemandStatusMachine"/>, nunca inferidas da sequência do enum.
/// Por isso os valores são persistidos como texto.
/// </summary>
public enum DemandStatus
{
    Created,
    Assigned,
    Analyzing,
    AwaitingInformation,
    AwaitingApproval,
    Approved,
    Planning,
    InDevelopment,
    Building,
    BuildFailed,
    ReadyForTesting,
    InTesting,
    TestFailed,
    Rework,
    ReadyForReview,
    InReview,
    ReviewFailed,
    ReadyForHomologation,
    Completed,
    Blocked,
    Paused,
    Cancelled
}

/// <summary>Natureza do trabalho pedido.</summary>
public enum DemandType
{
    Bug,
    Feature,
    Improvement,
    Refactoring,
    Investigation,
    DatabaseCorrection,
    Documentation,
    TechnicalDebt,
    Support
}

public enum DemandPriority
{
    Low,
    Medium,
    High,
    Critical
}

/// <summary>
/// Complexidade avaliada. <see cref="Unknown"/> é o valor inicial e é deliberado:
/// uma demanda recém-cadastrada não tem complexidade conhecida, e preencher um
/// palpite nesse momento contamina a calibração de estimativas futuras.
/// </summary>
public enum DemandComplexity
{
    Unknown,
    Trivial,
    Low,
    Medium,
    High,
    VeryHigh
}

/// <summary>
/// Confiança da estimativa. Enum, não percentual: um número como "75%" sugere
/// uma precisão que a investigação não sustenta (especificação, item 12).
/// </summary>
public enum EstimateConfidence
{
    Low,
    Medium,
    High
}

/// <summary>Quem provocou uma transição de situação.</summary>
public enum TransitionActor
{
    System,
    Human,
    Agent
}
