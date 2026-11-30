namespace VoxAgents.Domain.Demands;

/// <summary>
/// Registro imutável de uma transição de situação. Append-only, como a auditoria:
/// o histórico de uma demanda é a prova de como ela chegou onde está.
/// </summary>
public sealed class DemandStatusHistory
{
    public const int ReasonMaxLength = 2000;
    public const int ActorIdMaxLength = 200;

    private DemandStatusHistory()
    {
        // Construtor para materialização pelo EF Core.
    }

    public long Id { get; private set; }

    public Guid DemandId { get; private set; }

    /// <summary>Nulo apenas no registro de criação da demanda.</summary>
    public DemandStatus? FromStatus { get; private set; }

    public DemandStatus ToStatus { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public TransitionActor Actor { get; private set; }

    /// <summary>Identificador do ator: usuário humano ou agente.</summary>
    public string? ActorId { get; private set; }

    public string? Reason { get; private set; }

    /// <summary>Execução de agente que provocou a transição, quando houver.</summary>
    public Guid? ExecutionId { get; private set; }

    internal static DemandStatusHistory Create(
        Guid demandId,
        DemandStatus? fromStatus,
        DemandStatus toStatus,
        DateTimeOffset occurredAt,
        TransitionActor actor,
        string? actorId,
        string? reason,
        Guid? executionId = null)
    {
        return new DemandStatusHistory
        {
            DemandId = demandId,
            FromStatus = fromStatus,
            ToStatus = toStatus,
            OccurredAt = occurredAt.ToUniversalTime(),
            Actor = actor,
            ActorId = Clip(actorId, ActorIdMaxLength),
            Reason = Clip(reason, ReasonMaxLength),
            ExecutionId = executionId
        };
    }

    private static string? Clip(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
