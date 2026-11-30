using System.Text.Json;
using VoxAgents.Application.Abstractions;
using VoxAgents.Application.Ai;
using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Auditing;
using VoxAgents.Domain.Demands;
using VoxAgents.Domain.Executions;

namespace VoxAgents.Application.Demands;

/// <summary>Consultas de análise e início de execução de agente.</summary>
public interface IDemandAnalysisQuery
{
    Task<IReadOnlyList<DemandAnalysis>> ListAnalysesAsync(
        Guid demandId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AgentExecution>> ListExecutionsAsync(
        Guid demandId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AgentToolExecution>> ListToolExecutionsAsync(
        Guid demandId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Inicia uma execução de agente e consulta o resultado.
///
/// O início faz a transição <c>Assigned → Analyzing</c> antes de acionar o motor:
/// a situação da demanda precisa refletir o que está acontecendo de verdade, e
/// não depois que o trabalho terminou.
/// </summary>
public sealed class DemandAnalysisService(
    IDemandRepository demands,
    IAgentRepository agents,
    IAgentExecutionRepository executions,
    IDemandAnalysisQuery query,
    IAgentExecutionEngine engine,
    IAiUsageReader usageReader,
    IAuditTrail auditTrail,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<StartExecutionResponse> StartAsync(
        Guid demandId,
        StartExecutionRequest request,
        string actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var demand = await demands.FindByIdForTransitionAsync(demandId, cancellationToken)
                         .ConfigureAwait(false)
                     ?? throw new EntityNotFoundException(nameof(Demand), demandId);

        if (demand.DeveloperAgentId is not { } agentId)
        {
            throw new ConflictException(
                "A demanda não tem agente desenvolvedor atribuído. Atribua antes de iniciar a análise.");
        }

        var agent = await agents.FindByIdAsync(agentId, cancellationToken).ConfigureAwait(false)
                    ?? throw new EntityNotFoundException(nameof(Agent), agentId);

        if (agent.Status == AgentOperationalStatus.Disabled)
        {
            throw new ConflictException($"O agente '{agent.Name}' está desativado.");
        }

        var now = timeProvider.GetUtcNow();

        // A situação muda ANTES do trabalho: um painel que mostra 'Assigned'
        // enquanto o agente investiga está mentindo sobre o estado real.
        if (demand.Status == DemandStatus.Assigned)
        {
            demand.TransitionTo(
                DemandStatus.Analyzing, now, TransitionActor.Human, actorId,
                "Análise técnica iniciada.");
        }
        else if (demand.Status != DemandStatus.Analyzing)
        {
            throw new InvalidDemandTransitionException(
                demand.Status, DemandStatus.Analyzing,
                "A análise só pode ser iniciada de 'Assigned' ou retomada de 'Analyzing'.");
        }

        var objective = string.IsNullOrWhiteSpace(request.Objective)
            ? $"Analisar a demanda '{demand.Title}' e produzir estimativa fundamentada."
            : request.Objective;

        var execution = AgentExecution.Create(
            demand.Id, agent.Id, objective, now, agent.Configuration.CostCurrency);

        executions.Add(execution);
        agent.SetStatus(AgentOperationalStatus.Analyzing, now);

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Agent, "ExecutionRequested", AuditOutcome.Succeeded,
            AuditActorType.Human, actorId,
            subjectType: nameof(Demand), subjectId: demand.Id.ToString(),
            detail: $"Execução solicitada para o agente '{agent.Name}'.",
            correlationId: execution.Id.ToString("N")),
            cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var outcome = await engine.RunAsync(execution.Id, cancellationToken).ConfigureAwait(false);

        return new StartExecutionResponse(
            execution.Id,
            outcome.Status,
            outcome.DemandStatus ?? demand.Status,
            outcome.AnalysisId,
            outcome.Iterations,
            outcome.ToolCalls,
            outcome.TotalCost,
            outcome.Message);
    }

    /// <summary>
    /// Devolve as análises da demanda com os passos, as chamadas de ferramenta e o
    /// custo.
    ///
    /// Os três juntos são o que torna a análise <b>verificável</b>: o texto diz o
    /// que o agente concluiu, as chamadas de ferramenta provam o que ele leu, e o
    /// custo diz quanto isso valeu.
    /// </summary>
    public async Task<DemandAnalysisListResponse> GetAnalysesAsync(
        Guid demandId, CancellationToken cancellationToken = default)
    {
        var demand = await demands.FindByIdForTransitionAsync(demandId, cancellationToken)
                         .ConfigureAwait(false)
                     ?? throw new EntityNotFoundException(nameof(Demand), demandId);

        var analyses = await query.ListAnalysesAsync(demandId, cancellationToken)
            .ConfigureAwait(false);

        var executionList = await query.ListExecutionsAsync(demandId, cancellationToken)
            .ConfigureAwait(false);

        var toolExecutions = await query.ListToolExecutionsAsync(demandId, cancellationToken)
            .ConfigureAwait(false);

        var mapped = analyses
            .Select(analysis =>
            {
                var execution = executionList.FirstOrDefault(e => e.Id == analysis.ExecutionId);

                var steps = execution?.Steps
                    .OrderBy(s => s.Sequence)
                    .Select(s => new ExecutionStepResponse(
                        s.Sequence, s.Kind, s.StartedAt, s.FinishedAt, s.Succeeded,
                        s.OutputPreview, s.FailureReason,
                        s.InputTokens, s.OutputTokens, s.EstimatedCost))
                    .ToArray() ?? [];

                var tools = toolExecutions
                    .Where(t => t.ExecutionId == analysis.ExecutionId)
                    .OrderBy(t => t.OccurredAt)
                    .Select(t => new ToolExecutionResponse(
                        t.ToolName, t.Status, t.OccurredAt, t.DurationMs,
                        t.IsWriteOperation, t.ParametersJson, t.Message))
                    .ToArray();

                var cost = execution is null
                    ? null
                    : new ExecutionCostResponse(
                        execution.ModelCallCount,
                        execution.TotalInputTokens,
                        execution.TotalOutputTokens,
                        execution.TotalCachedInputTokens,
                        execution.TotalEstimatedCost,
                        execution.CostCurrency);

                return new DemandAnalysisResponse(
                    analysis.Id,
                    analysis.DemandId,
                    analysis.AgentId,
                    analysis.ExecutionId,
                    analysis.CreatedAt,
                    analysis.Summary,
                    analysis.InvestigationSummary,
                    ParseJson(analysis.AffectedObjectsJson),
                    ParseJson(analysis.DependenciesJson),
                    ParseJson(analysis.ImplementationStepsJson),
                    ParseJson(analysis.RisksJson),
                    ParseJson(analysis.AssumptionsJson),
                    ParseJson(analysis.BlockersJson),
                    ParseJson(analysis.OpenQuestionsJson),
                    ParseJson(analysis.SuspiciousContentJson),
                    analysis.RequiresApproval,
                    analysis.Estimate is { } estimate
                        ? new EstimateResponse(
                            estimate.Complexity,
                            estimate.HumanEffortMinutesMin,
                            estimate.HumanEffortMinutesMax,
                            estimate.EstimatedAgentMinutesMin,
                            estimate.EstimatedAgentMinutesMax,
                            estimate.ConfidenceLevel,
                            estimate.ActualAgentMinutes,
                            estimate.AgentTimeWithinEstimate)
                        : null,
                    steps,
                    tools,
                    cost);
            })
            .ToArray();

        return new DemandAnalysisListResponse(
            demand.Id, demand.Status, demand.IsApproved, mapped.Length, mapped);
    }

    /// <summary>Consumo acumulado da demanda, para a central de custos.</summary>
    public Task<(int ModelCalls, long Tokens, decimal Cost)> GetUsageAsync(
        Guid demandId, CancellationToken cancellationToken = default) =>
        usageReader.GetDemandUsageAsync(demandId, cancellationToken);

    /// <summary>
    /// Converte o JSON gravado em <see cref="JsonElement"/>.
    ///
    /// JSON inválido devolve um array vazio em vez de derrubar a consulta: o
    /// conteúdo foi gravado por uma versão anterior do motor e não vale perder o
    /// resto da análise por causa de uma lista.
    /// </summary>
    private static JsonElement ParseJson(string json)
    {
        try
        {
            return JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json)
                .RootElement.Clone();
        }
        catch (JsonException)
        {
            return JsonDocument.Parse("[]").RootElement.Clone();
        }
    }
}
