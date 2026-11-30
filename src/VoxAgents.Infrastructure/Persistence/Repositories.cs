using Microsoft.EntityFrameworkCore;
using VoxAgents.Application.Abstractions;
using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Demands;
using VoxAgents.Domain.Projects;

namespace VoxAgents.Infrastructure.Persistence;

/// <summary>
/// Confirmação das alterações pendentes do contexto.
///
/// Não é um Repository genérico sobre o EF Core: o <see cref="VoxAgentsDbContext"/>
/// já é a unidade de trabalho, e esta classe só o expõe pela porta da camada de
/// aplicação, para que ela não precise conhecer o ORM.
/// </summary>
internal sealed class UnitOfWork(VoxAgentsDbContext dbContext) : IUnitOfWork
{
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

internal sealed class AgentRepository(VoxAgentsDbContext dbContext) : IAgentRepository
{
    /// <summary>
    /// Carrega o agregado inteiro. Um agente sem configuração, modelo e permissões
    /// não é utilizável, e carregá-los em consultas separadas geraria N+1 em toda
    /// listagem.
    /// </summary>
    private IQueryable<Agent> FullGraph => dbContext.Agents
        .Include(a => a.Configuration)
        .Include(a => a.ModelConfiguration)
        .Include(a => a.Skills)
        .Include(a => a.Permissions);

    public Task<Agent?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        FullGraph.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

    public Task<Agent?> FindByNameAsync(string name, CancellationToken cancellationToken = default) =>
        FullGraph.FirstOrDefaultAsync(a => a.Name == name, cancellationToken);

    public async Task<IReadOnlyList<Agent>> ListAsync(
        bool includeDisabled = false, CancellationToken cancellationToken = default)
    {
        var query = FullGraph.AsNoTracking();

        if (!includeDisabled)
        {
            query = query.Where(a => a.Status != AgentOperationalStatus.Disabled);
        }

        return await query
            .OrderBy(a => a.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Agents.AnyAsync(a => a.Id == id, cancellationToken);

    public void Add(Agent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        dbContext.Agents.Add(agent);
    }
}

internal sealed class ProjectRepository(VoxAgentsDbContext dbContext) : IProjectRepository
{
    public Task<Project?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Projects.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public Task<Project?> FindByIdWithWorkspacesAsync(
        Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Projects
            .Include(p => p.Workspaces)
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public Task<Project?> FindByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var normalized = code.Trim().ToLowerInvariant();
        return dbContext.Projects.FirstOrDefaultAsync(p => p.Code == normalized, cancellationToken);
    }

    public async Task<IReadOnlyList<Project>> ListAsync(
        bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        var query = dbContext.Projects.AsNoTracking();

        if (!includeInactive)
        {
            query = query.Where(p => p.IsActive);
        }

        return await query
            .OrderBy(p => p.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ProjectWorkspace>> ListWorkspacesAsync(
        Guid projectId, CancellationToken cancellationToken = default) =>
        await dbContext.ProjectWorkspaces
            .AsNoTracking()
            .Where(w => w.ProjectId == projectId)
            .OrderBy(w => w.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public void Add(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        dbContext.Projects.Add(project);
    }
}

internal sealed class DemandRepository(VoxAgentsDbContext dbContext) : IDemandRepository
{
    public Task<Demand?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Demands.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    /// <summary>
    /// Carrega a demanda com as análises.
    ///
    /// As análises são obrigatórias aqui porque <c>Complete</c> e
    /// <c>RegisterApproval</c> verificam <c>HasAnalysis</c>: sem elas carregadas,
    /// a coleção viria vazia e a pré-condição falharia por engano — uma demanda
    /// com análise seria recusada como se não tivesse.
    ///
    /// O histórico não é carregado: ele só cresce, e a transição não o consulta.
    /// </summary>
    public Task<Demand?> FindByIdForTransitionAsync(
        Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Demands
            .Include(d => d.Analyses)
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Demand>> ListAsync(
        Guid? projectId = null,
        DemandStatus? status = null,
        Guid? developerAgentId = null,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.Demands.AsNoTracking();

        if (projectId is { } project)
        {
            query = query.Where(d => d.ProjectId == project);
        }

        if (status is { } s)
        {
            query = query.Where(d => d.Status == s);
        }

        if (developerAgentId is { } developer)
        {
            query = query.Where(d => d.DeveloperAgentId == developer);
        }

        return await query
            .OrderByDescending(d => d.Priority)
            .ThenBy(d => d.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DemandStatusHistory>> ListStatusHistoryAsync(
        Guid demandId, CancellationToken cancellationToken = default) =>
        await dbContext.DemandStatusHistory
            .AsNoTracking()
            .Where(h => h.DemandId == demandId)
            .OrderBy(h => h.OccurredAt)
            .ThenBy(h => h.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<bool> ExternalIdExistsAsync(
        string externalId, CancellationToken cancellationToken = default)
    {
        var normalized = externalId.Trim();
        return dbContext.Demands.AnyAsync(d => d.ExternalId == normalized, cancellationToken);
    }

    public void Add(Demand demand)
    {
        ArgumentNullException.ThrowIfNull(demand);
        dbContext.Demands.Add(demand);
    }
}
