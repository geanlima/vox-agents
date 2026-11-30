using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Demands;
using VoxAgents.Domain.Projects;

namespace VoxAgents.Application.Abstractions;

/// <summary>
/// Confirmação das alterações pendentes.
///
/// Existe como porta própria, separada dos repositórios, para que um caso de uso
/// possa alterar duas entidades e gravar tudo numa transação — por exemplo a
/// transição de uma demanda e o registro de auditoria correspondente.
/// </summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

public interface IAgentRepository
{
    Task<Agent?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Agent?> FindByNameAsync(string name, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Agent>> ListAsync(
        bool includeDisabled = false, CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default);

    void Add(Agent agent);
}

public interface IProjectRepository
{
    Task<Project?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Carrega o projeto com os workspaces, para validar duplicidade de diretório.</summary>
    Task<Project?> FindByIdWithWorkspacesAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Project?> FindByCodeAsync(string code, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Project>> ListAsync(
        bool includeInactive = false, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProjectWorkspace>> ListWorkspacesAsync(
        Guid projectId, CancellationToken cancellationToken = default);

    void Add(Project project);
}

public interface IDemandRepository
{
    Task<Demand?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Carrega a demanda com o histórico e as análises. Necessário para qualquer
    /// transição: as pré-condições de conclusão dependem das análises.
    /// </summary>
    Task<Demand?> FindByIdForTransitionAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Demand>> ListAsync(
        Guid? projectId = null,
        DemandStatus? status = null,
        Guid? developerAgentId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DemandStatusHistory>> ListStatusHistoryAsync(
        Guid demandId, CancellationToken cancellationToken = default);

    Task<bool> ExternalIdExistsAsync(string externalId, CancellationToken cancellationToken = default);

    void Add(Demand demand);
}
