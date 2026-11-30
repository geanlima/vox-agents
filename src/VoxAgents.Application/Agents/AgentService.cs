using VoxAgents.Application.Abstractions;
using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Auditing;

namespace VoxAgents.Application.Agents;

/// <summary>
/// Casos de uso de agentes.
///
/// Toda concessão de permissão é auditada, inclusive a do cadastro. Sem isso,
/// "quem deu ao agente permissão de push?" ficaria sem resposta — e a resposta é
/// sempre um humano, porque não existe ferramenta que conceda permissão.
/// </summary>
public sealed class AgentService(
    IAgentRepository agents,
    IAuditTrail auditTrail,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<AgentResponse> CreateAsync(
        CreateAgentRequest request,
        string actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var existing = await agents.FindByNameAsync(request.Name, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            throw new ConflictException($"Já existe um agente com o nome '{request.Name}'.");
        }

        var now = timeProvider.GetUtcNow();

        var configuration = AgentConfiguration.Create(
            request.SystemInstructions,
            request.MaxConcurrentAssignments,
            request.MaxIterationsPerExecution,
            request.MaxModelCallsPerDemand,
            request.MaxTokensPerDemand,
            request.MaxCostPerDemand,
            request.CostCurrency);

        var modelConfiguration = AgentModelConfiguration.Create(
            request.Provider,
            request.PrimaryModelId,
            request.FallbackModelId,
            request.ReasoningEffort,
            request.MaxOutputTokens,
            request.MaxContextTokens);

        var agent = Agent.Create(
            request.Name,
            request.ProfessionalName,
            request.Role,
            request.Seniority,
            configuration,
            modelConfiguration,
            now,
            request.Department,
            request.Description,
            request.Personality,
            request.Language);

        foreach (var skill in request.Skills ?? [])
        {
            agent.AddSkill(AgentSkill.Create(agent.Id, skill.Name, skill.ProficiencyLevel, skill.Category));
        }

        foreach (var permission in request.Permissions ?? [])
        {
            agent.GrantPermission(permission, now, actorId);
        }

        agents.Add(agent);

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Agent, "AgentCreated", AuditOutcome.Succeeded,
            AuditActorType.Human, actorId,
            subjectType: nameof(Agent), subjectId: agent.Id.ToString(),
            detail: $"Agente '{agent.Name}' criado. Provedor: {request.Provider}, " +
                    $"modelo: {request.PrimaryModelId}. " +
                    $"Permissões concedidas: {agent.Permissions.Count} " +
                    $"(escrita: {agent.Permissions.Count(p => p.IsWriteOperation)})."),
            cancellationToken).ConfigureAwait(false);

        // Cada permissão de escrita ganha um registro próprio: é o tipo de
        // concessão que alguém vai querer auditar individualmente.
        foreach (var permission in agent.Permissions.Where(p => p.IsWriteOperation))
        {
            await auditTrail.RecordAsync(AuditLog.Create(
                now, AuditCategory.Security, "WritePermissionGranted", AuditOutcome.Succeeded,
                AuditActorType.Human, actorId,
                subjectType: nameof(Agent), subjectId: agent.Id.ToString(),
                detail: $"Permissão de escrita '{permission.Kind}' concedida ao agente '{agent.Name}'."),
                cancellationToken).ConfigureAwait(false);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Map(agent);
    }

    public async Task<AgentResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var agent = await agents.FindByIdAsync(id, cancellationToken).ConfigureAwait(false)
                    ?? throw new EntityNotFoundException(nameof(Agent), id);

        return Map(agent);
    }

    public async Task<IReadOnlyList<AgentResponse>> ListAsync(
        bool includeDisabled = false, CancellationToken cancellationToken = default)
    {
        var result = await agents.ListAsync(includeDisabled, cancellationToken).ConfigureAwait(false);
        return [.. result.Select(Map)];
    }

    /// <summary>
    /// Concede uma permissão a um agente já cadastrado. Ato humano, auditado.
    /// </summary>
    public async Task<AgentResponse> GrantPermissionAsync(
        Guid agentId,
        GrantPermissionRequest request,
        string actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var agent = await agents.FindByIdAsync(agentId, cancellationToken).ConfigureAwait(false)
                    ?? throw new EntityNotFoundException(nameof(Agent), agentId);

        var now = timeProvider.GetUtcNow();
        var isWrite = AgentPermissions.IsWriteOperation(request.Kind);

        agent.GrantPermission(request.Kind, now, actorId);

        await auditTrail.RecordAsync(AuditLog.Create(
            now,
            isWrite ? AuditCategory.Security : AuditCategory.Agent,
            isWrite ? "WritePermissionGranted" : "PermissionGranted",
            AuditOutcome.Succeeded,
            AuditActorType.Human, actorId,
            subjectType: nameof(Agent), subjectId: agent.Id.ToString(),
            detail: $"Permissão '{request.Kind}' concedida ao agente '{agent.Name}'."),
            cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Map(agent);
    }

    public async Task<AgentResponse> RevokePermissionAsync(
        Guid agentId,
        AgentPermissionKind kind,
        string actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var agent = await agents.FindByIdAsync(agentId, cancellationToken).ConfigureAwait(false)
                    ?? throw new EntityNotFoundException(nameof(Agent), agentId);

        var now = timeProvider.GetUtcNow();
        agent.RevokePermission(kind);

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Security, "PermissionRevoked", AuditOutcome.Succeeded,
            AuditActorType.Human, actorId,
            subjectType: nameof(Agent), subjectId: agent.Id.ToString(),
            detail: $"Permissão '{kind}' revogada do agente '{agent.Name}'."),
            cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Map(agent);
    }

    public async Task<AgentResponse> SetEnabledAsync(
        Guid agentId,
        bool enabled,
        string actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var agent = await agents.FindByIdAsync(agentId, cancellationToken).ConfigureAwait(false)
                    ?? throw new EntityNotFoundException(nameof(Agent), agentId);

        var now = timeProvider.GetUtcNow();

        if (enabled)
        {
            agent.Enable(now);
        }
        else
        {
            agent.Disable(now);
        }

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Agent, enabled ? "AgentEnabled" : "AgentDisabled",
            AuditOutcome.Succeeded, AuditActorType.Human, actorId,
            subjectType: nameof(Agent), subjectId: agent.Id.ToString()),
            cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Map(agent);
    }

    private static AgentResponse Map(Agent agent) => new(
        agent.Id,
        agent.Name,
        agent.ProfessionalName,
        agent.Role,
        agent.Department,
        agent.Seniority,
        agent.Description,
        agent.Personality,
        agent.Language,
        agent.Status,
        agent.CreatedAt,
        agent.LastActivityAt,
        new AgentModelResponse(
            agent.ModelConfiguration.Provider,
            agent.ModelConfiguration.PrimaryModelId,
            agent.ModelConfiguration.FallbackModelId,
            agent.ModelConfiguration.ReasoningEffort,
            agent.ModelConfiguration.MaxOutputTokens,
            agent.ModelConfiguration.MaxContextTokens),
        new AgentLimitsResponse(
            agent.Configuration.MaxConcurrentAssignments,
            agent.Configuration.MaxIterationsPerExecution,
            agent.Configuration.MaxModelCallsPerDemand,
            agent.Configuration.MaxTokensPerDemand,
            agent.Configuration.MaxCostPerDemand,
            agent.Configuration.CostCurrency),
        new AgentIndicatorsResponse(
            agent.DemandsReceived,
            agent.DemandsCompleted,
            agent.DemandsCancelled,
            agent.DemandsBlocked,
            agent.DemandsRejectedByTester,
            agent.ApprovalRate,
            agent.ReworkRate),
        [.. agent.Skills.Select(s => new AgentSkillResponse(s.Name, s.ProficiencyLevel, s.Category))],
        [.. agent.Permissions.Select(p => new AgentPermissionResponse(
            p.Kind, p.IsWriteOperation, p.GrantedAt, p.GrantedBy))]);
}
