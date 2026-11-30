using Microsoft.EntityFrameworkCore;
using VoxAgents.Application.Demands;
using VoxAgents.Domain.Demands;
using VoxAgents.Domain.Executions;

namespace VoxAgents.Infrastructure.Persistence;

/// <summary>
/// Consultas de leitura da análise.
///
/// Separadas dos repositórios de escrita de propósito: tudo aqui é
/// <c>AsNoTracking</c>, e misturar com o repositório que rastreia entidades
/// convidaria a uma consulta de relatório rastreando centenas de passos sem
/// necessidade.
/// </summary>
internal sealed class DemandAnalysisQuery(VoxAgentsDbContext dbContext) : IDemandAnalysisQuery
{
    public async Task<IReadOnlyList<DemandAnalysis>> ListAnalysesAsync(
        Guid demandId, CancellationToken cancellationToken = default) =>
        await dbContext.DemandAnalyses
            .AsNoTracking()
            .Include(a => a.Estimate)
            .Where(a => a.DemandId == demandId)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<AgentExecution>> ListExecutionsAsync(
        Guid demandId, CancellationToken cancellationToken = default) =>
        await dbContext.AgentExecutions
            .AsNoTracking()
            .Include(e => e.Steps)
            .Where(e => e.DemandId == demandId)
            .OrderBy(e => e.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<AgentToolExecution>> ListToolExecutionsAsync(
        Guid demandId, CancellationToken cancellationToken = default) =>
        await dbContext.AgentToolExecutions
            .AsNoTracking()
            .Where(t => t.DemandId == demandId)
            .OrderBy(t => t.OccurredAt)
            .ThenBy(t => t.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
}
