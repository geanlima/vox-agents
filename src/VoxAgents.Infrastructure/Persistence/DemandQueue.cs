using Microsoft.EntityFrameworkCore;
using VoxAgents.Application.Abstractions;
using VoxAgents.Domain.Auditing;
using VoxAgents.Domain.Demands;

namespace VoxAgents.Infrastructure.Persistence;

/// <summary>
/// Fila de demandas prontas para análise.
///
/// A aquisição e a transição para <c>Analyzing</c> são inseparáveis: se fossem
/// duas operações, dois workers poderiam pegar a mesma demanda entre uma e outra.
/// Por isso as duas acontecem na mesma transação curta — selecionar, transicionar,
/// confirmar — e só <b>depois</b> dela a execução longa começa. O bloqueio dura
/// milissegundos, não os trinta minutos da análise.
/// </summary>
internal sealed class DemandQueue(
    VoxAgentsDbContext dbContext,
    IDemandRepository demands,
    IAuditTrail auditTrail,
    TimeProvider timeProvider) : IDemandQueue
{
    public async Task<Guid?> TryClaimNextAsync(
        string workerId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workerId);

        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        // FOR UPDATE SKIP LOCKED: dois workers nunca pegam a mesma linha, e nenhum
        // deles espera pelo outro (ADR-010).
        //
        // A ordenação por prioridade usa CASE em vez de ORDER BY priority: a coluna
        // é texto (enums são persistidos como texto, por legibilidade), e ordem
        // alfabética decrescente colocaria 'Medium' antes de 'Critical'. É o tipo
        // de erro que passa em revisão e só aparece quando a demanda crítica fica
        // para depois.
        var ids = await dbContext.Database
            .SqlQuery<Guid>($"""
                SELECT id AS "Value"
                FROM demand
                WHERE status = 'Assigned'
                ORDER BY
                    CASE priority
                        WHEN 'Critical' THEN 0
                        WHEN 'High' THEN 1
                        WHEN 'Medium' THEN 2
                        ELSE 3
                    END,
                    created_at
                LIMIT 1
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (ids.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        var demandId = ids[0];

        var demand = await demands.FindByIdForTransitionAsync(demandId, cancellationToken)
            .ConfigureAwait(false);

        if (demand is null || demand.Status != DemandStatus.Assigned)
        {
            // Outro caminho mudou a demanda entre a seleção e a carga. Não é erro:
            // é a corrida acontecendo, e perder dela custa uma volta do laço.
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        var now = timeProvider.GetUtcNow();

        // A transição passa pelo domínio, não por UPDATE direto: é o que garante
        // DemandStatusHistory e a validação da máquina de estados.
        demand.TransitionTo(
            DemandStatus.Analyzing, now, TransitionActor.System, workerId,
            "Demanda adquirida da fila pelo host de execução.");

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Demand, "DemandClaimedFromQueue", AuditOutcome.Succeeded,
            AuditActorType.System, workerId,
            subjectType: nameof(Demand), subjectId: demand.Id.ToString(),
            detail: $"Prioridade {demand.Priority}, criada em {demand.CreatedAt:O}.",
            correlationId: demand.Id.ToString("N")),
            cancellationToken).ConfigureAwait(false);

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return demand.Id;
    }

    public async Task<int> CountWaitingAsync(CancellationToken cancellationToken = default) =>
        await dbContext.Demands
            .CountAsync(d => d.Status == DemandStatus.Assigned, cancellationToken)
            .ConfigureAwait(false);
}
