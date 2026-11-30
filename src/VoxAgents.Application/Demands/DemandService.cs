using VoxAgents.Application.Abstractions;
using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Auditing;
using VoxAgents.Domain.Demands;
using VoxAgents.Domain.Projects;

namespace VoxAgents.Application.Demands;

/// <summary>
/// Casos de uso de demandas.
///
/// Toda mudança de situação grava <c>DemandStatusHistory</c> (no domínio) e
/// <c>AuditLog</c> (aqui), na mesma transação. Os dois registros existem porque
/// respondem a perguntas diferentes: o histórico conta a vida da demanda; a
/// auditoria é a trilha transversal de tudo que aconteceu na plataforma.
/// </summary>
public sealed class DemandService(
    IDemandRepository demands,
    IProjectRepository projects,
    IAgentRepository agents,
    IAuditTrail auditTrail,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<DemandResponse> CreateAsync(
        CreateDemandRequest request,
        string actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var project = await projects.FindByIdAsync(request.ProjectId, cancellationToken)
                          .ConfigureAwait(false)
                      ?? throw new EntityNotFoundException(nameof(Project), request.ProjectId);

        if (!project.IsActive)
        {
            throw new ConflictException(
                $"O projeto '{project.Code}' está inativo e não aceita demandas novas.");
        }

        if (!string.IsNullOrWhiteSpace(request.ExternalId)
            && await demands.ExternalIdExistsAsync(request.ExternalId, cancellationToken)
                .ConfigureAwait(false))
        {
            throw new ConflictException(
                $"Já existe uma demanda com o identificador externo '{request.ExternalId}'.");
        }

        var now = timeProvider.GetUtcNow();

        var demand = Demand.Create(
            request.ProjectId,
            request.Title,
            request.Description,
            request.Type,
            request.Priority,
            now,
            request.AcceptanceCriteria,
            request.ExternalId,
            request.DueAt,
            request.MaxAutomaticReworkCycles);

        demands.Add(demand);

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Demand, "DemandCreated", AuditOutcome.Succeeded,
            AuditActorType.Human, actorId,
            subjectType: nameof(Demand), subjectId: demand.Id.ToString(),
            detail: $"Demanda '{demand.Title}' criada no projeto '{project.Code}'. " +
                    $"Tipo: {demand.Type}, prioridade: {demand.Priority}.",
            correlationId: demand.Id.ToString("N")),
            cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Map(demand);
    }

    public async Task<DemandResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var demand = await demands.FindByIdForTransitionAsync(id, cancellationToken).ConfigureAwait(false)
                     ?? throw new EntityNotFoundException(nameof(Demand), id);

        return Map(demand);
    }

    public async Task<IReadOnlyList<DemandResponse>> ListAsync(
        Guid? projectId = null,
        DemandStatus? status = null,
        Guid? developerAgentId = null,
        CancellationToken cancellationToken = default)
    {
        var result = await demands
            .ListAsync(projectId, status, developerAgentId, cancellationToken)
            .ConfigureAwait(false);

        return [.. result.Select(Map)];
    }

    public async Task<IReadOnlyList<DemandStatusHistoryResponse>> GetStatusHistoryAsync(
        Guid demandId, CancellationToken cancellationToken = default)
    {
        var demand = await demands.FindByIdAsync(demandId, cancellationToken).ConfigureAwait(false)
                     ?? throw new EntityNotFoundException(nameof(Demand), demandId);

        var history = await demands.ListStatusHistoryAsync(demand.Id, cancellationToken)
            .ConfigureAwait(false);

        return [.. history.Select(h => new DemandStatusHistoryResponse(
            h.Id, h.FromStatus, h.ToStatus, h.OccurredAt, h.Actor, h.ActorId, h.Reason, h.ExecutionId))];
    }

    /// <summary>
    /// Atribui a demanda. Verifica que os agentes existem e não estão desativados
    /// antes de atribuir: atribuir a um agente inexistente criaria uma demanda
    /// que nunca sai do lugar.
    /// </summary>
    public async Task<DemandResponse> AssignAsync(
        Guid demandId,
        AssignDemandRequest request,
        string actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var demand = await demands.FindByIdForTransitionAsync(demandId, cancellationToken)
                         .ConfigureAwait(false)
                     ?? throw new EntityNotFoundException(nameof(Demand), demandId);

        var developer = await agents.FindByIdAsync(request.DeveloperAgentId, cancellationToken)
                            .ConfigureAwait(false)
                        ?? throw new EntityNotFoundException(nameof(Agent), request.DeveloperAgentId);

        if (developer.Status == AgentOperationalStatus.Disabled)
        {
            throw new ConflictException(
                $"O agente '{developer.Name}' está desativado e não pode receber demandas.");
        }

        await EnsureAgentExistsAsync(request.TesterAgentId, cancellationToken).ConfigureAwait(false);
        await EnsureAgentExistsAsync(request.TechLeadAgentId, cancellationToken).ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();

        demand.Assign(
            request.DeveloperAgentId, now, TransitionActor.Human, actorId,
            request.TesterAgentId, request.TechLeadAgentId);

        developer.RegisterDemandReceived();

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Demand, "DemandAssigned", AuditOutcome.Succeeded,
            AuditActorType.Human, actorId,
            subjectType: nameof(Demand), subjectId: demand.Id.ToString(),
            detail: $"Atribuída ao agente '{developer.Name}'.",
            correlationId: demand.Id.ToString("N")),
            cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Map(demand);
    }

    /// <summary>
    /// Executa uma transição de situação.
    ///
    /// O domínio decide se é possível e se o ator tem autoridade. Aqui só se
    /// resolve o registro: a transição efetiva pode diferir da pedida quando o
    /// limite de retrabalho desvia para bloqueio, e a auditoria registra o que
    /// aconteceu de fato, não o que foi pedido.
    /// </summary>
    public async Task<DemandResponse> ChangeStatusAsync(
        Guid demandId,
        ChangeDemandStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var demand = await demands.FindByIdForTransitionAsync(demandId, cancellationToken)
                         .ConfigureAwait(false)
                     ?? throw new EntityNotFoundException(nameof(Demand), demandId);

        var now = timeProvider.GetUtcNow();
        var from = demand.Status;

        DemandStatus reached;

        try
        {
            reached = demand.TransitionTo(
                request.ToStatus, now, request.Actor, request.ActorId, request.Reason, request.ExecutionId);
        }
        catch (TransitionRequiresHumanActorException)
        {
            // Recusa por autoridade é sinal de segurança e precisa ficar registrada,
            // mesmo com a transação da transição desfeita.
            await auditTrail.RecordAsync(AuditLog.Create(
                now, AuditCategory.Security, "DemandTransitionDenied", AuditOutcome.Denied,
                ToAuditActorType(request.Actor), request.ActorId,
                subjectType: nameof(Demand), subjectId: demand.Id.ToString(),
                detail: $"Tentativa de levar a demanda de '{from}' para '{request.ToStatus}' " +
                        $"por ator '{request.Actor}', que não tem autoridade para isso.",
                correlationId: demand.Id.ToString("N")),
                cancellationToken).ConfigureAwait(false);

            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            throw;
        }

        var desviou = reached != request.ToStatus;

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Demand, "DemandStatusChanged", AuditOutcome.Succeeded,
            ToAuditActorType(request.Actor), request.ActorId,
            subjectType: nameof(Demand), subjectId: demand.Id.ToString(),
            detail: desviou
                ? $"'{from}' → '{reached}' (pedido: '{request.ToStatus}'; desviado pelo limite de " +
                  $"{demand.MaxAutomaticReworkCycles} ciclos automáticos de retrabalho). " +
                  $"Motivo: {request.Reason ?? "não informado"}"
                : $"'{from}' → '{reached}'. Motivo: {request.Reason ?? "não informado"}",
            correlationId: demand.Id.ToString("N")),
            cancellationToken).ConfigureAwait(false);

        await UpdateAgentIndicatorsAsync(demand, reached, cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Map(demand);
    }

    /// <summary>
    /// Registra a aprovação humana do desenvolvimento. Exige análise persistida.
    /// </summary>
    public async Task<DemandResponse> ApproveAsync(
        Guid demandId,
        ApproveDemandRequest request,
        string actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var demand = await demands.FindByIdForTransitionAsync(demandId, cancellationToken)
                         .ConfigureAwait(false)
                     ?? throw new EntityNotFoundException(nameof(Demand), demandId);

        var now = timeProvider.GetUtcNow();

        demand.RegisterApproval(now, actorId);

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Approval, "DemandApproved", AuditOutcome.Succeeded,
            AuditActorType.Human, actorId,
            subjectType: nameof(Demand), subjectId: demand.Id.ToString(),
            detail: $"Desenvolvimento aprovado. {request.Reason ?? string.Empty}".TrimEnd(),
            correlationId: demand.Id.ToString("N")),
            cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Map(demand);
    }

    /// <summary>
    /// Conclui a demanda por homologação humana. Exige análise e aprovação.
    /// </summary>
    public async Task<DemandResponse> CompleteAsync(
        Guid demandId,
        CompleteDemandRequest request,
        string actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var demand = await demands.FindByIdForTransitionAsync(demandId, cancellationToken)
                         .ConfigureAwait(false)
                     ?? throw new EntityNotFoundException(nameof(Demand), demandId);

        var now = timeProvider.GetUtcNow();

        demand.Complete(now, actorId);

        if (demand.DeveloperAgentId is { } developerId)
        {
            var developer = await agents.FindByIdAsync(developerId, cancellationToken)
                .ConfigureAwait(false);
            developer?.RegisterDemandCompleted();
        }

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Approval, "DemandCompleted", AuditOutcome.Succeeded,
            AuditActorType.Human, actorId,
            subjectType: nameof(Demand), subjectId: demand.Id.ToString(),
            detail: $"Homologação concluída. {request.Reason ?? string.Empty}".TrimEnd(),
            correlationId: demand.Id.ToString("N")),
            cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Map(demand);
    }

    private async Task EnsureAgentExistsAsync(Guid? agentId, CancellationToken cancellationToken)
    {
        if (agentId is not { } id)
        {
            return;
        }

        if (!await agents.ExistsAsync(id, cancellationToken).ConfigureAwait(false))
        {
            throw new EntityNotFoundException(nameof(Agent), id);
        }
    }

    private async Task UpdateAgentIndicatorsAsync(
        Demand demand, DemandStatus reached, CancellationToken cancellationToken)
    {
        if (demand.DeveloperAgentId is not { } developerId)
        {
            return;
        }

        var developer = await agents.FindByIdAsync(developerId, cancellationToken).ConfigureAwait(false);

        if (developer is null)
        {
            return;
        }

        switch (reached)
        {
            case DemandStatus.Cancelled:
                developer.RegisterDemandCancelled();
                break;
            case DemandStatus.Blocked:
                developer.RegisterDemandBlocked();
                break;
            case DemandStatus.TestFailed:
                developer.RegisterTesterRejection();
                break;
            default:
                break;
        }
    }

    private static AuditActorType ToAuditActorType(TransitionActor actor) => actor switch
    {
        TransitionActor.Human => AuditActorType.Human,
        TransitionActor.Agent => AuditActorType.Agent,
        _ => AuditActorType.System
    };

    private static DemandResponse Map(Demand demand) => new(
        demand.Id,
        demand.ExternalId,
        demand.ProjectId,
        demand.Title,
        demand.Description,
        demand.Type,
        demand.Priority,
        demand.Complexity,
        demand.AcceptanceCriteria,
        demand.Status,
        demand.PreviousStatus,
        demand.DeveloperAgentId,
        demand.TesterAgentId,
        demand.TechLeadAgentId,
        demand.CreatedAt,
        demand.StartedAt,
        demand.CompletedAt,
        demand.DueAt,
        demand.Branch,
        demand.WorkspacePath,
        demand.IsApproved,
        demand.ApprovedAt,
        demand.ApprovedBy,
        demand.ReworkCycles,
        demand.MaxAutomaticReworkCycles,
        demand.HasAnalysis,
        [.. DemandStatusMachine.AllowedTransitionsFrom(demand.Status).Order()]);
}
