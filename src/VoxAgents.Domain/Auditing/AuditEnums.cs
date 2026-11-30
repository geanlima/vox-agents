namespace VoxAgents.Domain.Auditing;

/// <summary>Area funcional do evento auditado.</summary>
public enum AuditCategory
{
    System = 0,
    Security = 1,
    Agent = 2,
    Demand = 3,
    Tool = 4,
    Approval = 5,
    Cost = 6,
    Data = 7
}

/// <summary>Natureza de quem originou o evento.</summary>
public enum AuditActorType
{
    System = 0,
    Human = 1,
    Agent = 2
}

/// <summary>
/// Desfecho do evento. <see cref="Denied"/> existe separado de <see cref="Failed"/>
/// porque recusa por permissao e um sinal de seguranca, nao um erro de execucao.
/// </summary>
public enum AuditOutcome
{
    Succeeded = 0,
    Failed = 1,
    Denied = 2,
    Pending = 3
}
