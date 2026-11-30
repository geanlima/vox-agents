namespace VoxAgents.Domain.Auditing;

/// <summary>
/// Registro imutavel de auditoria (append-only). Nunca e alterado nem removido.
///
/// Decisao deliberada: a criacao de um registro de auditoria nao lanca excecao por
/// conteudo longo demais; o detalhe e truncado. Auditoria que derruba a operacao
/// auditada incentiva a desligar a auditoria.
/// </summary>
public sealed class AuditLog
{
    public const int ActionMaxLength = 120;
    public const int IdentifierMaxLength = 200;
    public const int DetailMaxLength = 4000;
    public const int CorrelationIdMaxLength = 64;

    private AuditLog()
    {
        // Construtor para materializacao pelo EF Core.
    }

    public long Id { get; private set; }

    /// <summary>Momento do evento, sempre em UTC.</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    public AuditCategory Category { get; private set; }

    /// <summary>Verbo do evento, por exemplo "DemandStatusChanged" ou "ToolExecutionDenied".</summary>
    public string Action { get; private set; } = string.Empty;

    public AuditActorType ActorType { get; private set; }

    /// <summary>Identificador do ator. Nulo quando o ator e o proprio sistema.</summary>
    public string? ActorId { get; private set; }

    /// <summary>Tipo da entidade afetada, por exemplo "Demand".</summary>
    public string? SubjectType { get; private set; }

    /// <summary>Identificador da entidade afetada.</summary>
    public string? SubjectId { get; private set; }

    public AuditOutcome Outcome { get; private set; }

    /// <summary>
    /// Detalhe legivel do evento. Nao deve conter credenciais, chaves de API
    /// nem dados pessoais sensiveis (ver docs/SECURITY.md).
    /// </summary>
    public string? Detail { get; private set; }

    /// <summary>Correlaciona registros de uma mesma requisicao ou execucao de agente.</summary>
    public string? CorrelationId { get; private set; }

    /// <summary>Indica que <see cref="Detail"/> foi cortado por exceder o limite.</summary>
    public bool DetailTruncated { get; private set; }

    public static AuditLog Create(
        DateTimeOffset occurredAt,
        AuditCategory category,
        string action,
        AuditOutcome outcome,
        AuditActorType actorType = AuditActorType.System,
        string? actorId = null,
        string? subjectType = null,
        string? subjectId = null,
        string? detail = null,
        string? correlationId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        if (action.Length > ActionMaxLength)
        {
            throw new ArgumentException(
                $"Action excede {ActionMaxLength} caracteres.", nameof(action));
        }

        var truncated = detail is not null && detail.Length > DetailMaxLength;

        return new AuditLog
        {
            OccurredAt = occurredAt.ToUniversalTime(),
            Category = category,
            Action = action,
            Outcome = outcome,
            ActorType = actorType,
            ActorId = Clip(actorId, IdentifierMaxLength),
            SubjectType = Clip(subjectType, IdentifierMaxLength),
            SubjectId = Clip(subjectId, IdentifierMaxLength),
            Detail = Clip(detail, DetailMaxLength),
            CorrelationId = Clip(correlationId, CorrelationIdMaxLength),
            DetailTruncated = truncated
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
