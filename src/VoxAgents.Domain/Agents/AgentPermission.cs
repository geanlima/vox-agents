using System.Diagnostics.CodeAnalysis;

namespace VoxAgents.Domain.Agents;

/// <summary>
/// Permissão concedida a um agente.
///
/// Guarda quem concedeu e quando. Sem isso, "quem autorizou o agente a fazer
/// commit?" seria uma pergunta sem resposta.
/// </summary>
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification =
        "CA1711 reserva o sufixo 'Permission' para derivados de CodeAccessPermission, " +
        "hierarquia de CAS do .NET Framework que não existe aqui. 'AgentPermission' é o " +
        "nome da entidade na especificação do produto e renomeá-la afastaria o código do domínio.")]
public sealed class AgentPermission
{
    public const int GrantedByMaxLength = 200;

    private AgentPermission()
    {
        // Construtor para materialização pelo EF Core.
    }

    public Guid Id { get; private set; }

    public Guid AgentId { get; private set; }

    public AgentPermissionKind Kind { get; private set; }

    public DateTimeOffset GrantedAt { get; private set; }

    /// <summary>Quem concedeu. Sempre um humano: não há ferramenta que conceda permissão.</summary>
    public string GrantedBy { get; private set; } = string.Empty;

    /// <summary>True se a permissão altera estado fora da plataforma.</summary>
    public bool IsWriteOperation => AgentPermissions.IsWriteOperation(Kind);

    internal static AgentPermission Create(
        Guid agentId,
        AgentPermissionKind kind,
        DateTimeOffset grantedAt,
        string grantedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantedBy);

        return new AgentPermission
        {
            Id = Guid.CreateVersion7(),
            AgentId = agentId,
            Kind = kind,
            GrantedAt = grantedAt.ToUniversalTime(),
            GrantedBy = grantedBy.Trim()[..Math.Min(grantedBy.Trim().Length, GrantedByMaxLength)]
        };
    }
}
