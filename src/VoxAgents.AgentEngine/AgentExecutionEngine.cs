using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using VoxAgents.Application.Abstractions;
using VoxAgents.Application.Ai;
using VoxAgents.Application.Tools;
using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Auditing;
using VoxAgents.Domain.Demands;
using VoxAgents.Domain.Executions;

namespace VoxAgents.AgentEngine;

/// <summary>
/// Conduz uma execução de agente sobre uma demanda.
///
/// Esta classe é a invariante 1 da arquitetura em código: <b>o motor nunca confia
/// no modelo para controlar o fluxo</b>. O modelo diz o que quer fazer; quem
/// decide se pode, quanto custa, se o limite estourou e qual transição acontece é
/// este laço, em C# determinístico.
///
/// Ordem de cada iteração, e nenhuma etapa é opcional:
///
/// <list type="number">
///   <item>cancelamento pedido;</item>
///   <item>teto de iterações;</item>
///   <item>timeout da execução;</item>
///   <item>pedir a decisão ao modelo (com gate de orçamento dentro);</item>
///   <item>registrar o passo;</item>
///   <item>executar a ação, com detecção de repetição;</item>
///   <item>gravar checkpoint.</item>
/// </list>
///
/// Três mecanismos independentes contra laço infinito, porque um só falha: teto de
/// iterações, detecção de repetição de ferramenta e timeout global.
/// </summary>
public sealed class AgentExecutionEngine(
    IAgentExecutionRepository executions,
    IDemandRepository demands,
    IProjectRepository projects,
    IAgentRepository agents,
    IToolRegistry toolRegistry,
    IAgentToolInvoker toolInvoker,
    AiCompletionService ai,
    IWorkspaceFileValidator fileValidator,
    IAuditTrail auditTrail,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IAgentExecutionEngine
{
    /// <summary>
    /// Repetições consecutivas da mesma chamada antes de declarar laço.
    ///
    /// Duas, não uma: repetir uma leitura logo depois de uma recusa pode ser
    /// tentativa legítima com parâmetro corrigido, e o parâmetro faz parte da
    /// assinatura. Três iguais em sequência não é mais tentativa.
    /// </summary>
    public const int MaxRepeatedToolCalls = 2;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<AgentExecutionOutcome> RunAsync(
        Guid executionId, CancellationToken cancellationToken = default)
    {
        var execution = await executions.FindByIdAsync(executionId, cancellationToken)
                            .ConfigureAwait(false)
                        ?? throw new EntityNotFoundException(nameof(AgentExecution), executionId);

        var demand = await demands.FindByIdForTransitionAsync(execution.DemandId, cancellationToken)
                         .ConfigureAwait(false)
                     ?? throw new EntityNotFoundException(nameof(Demand), execution.DemandId);

        var agent = await agents.FindByIdAsync(execution.AgentId, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw new EntityNotFoundException(nameof(Agent), execution.AgentId);

        var project = await projects.FindByIdWithWorkspacesAsync(demand.ProjectId, cancellationToken)
                          .ConfigureAwait(false)
                      ?? throw new EntityNotFoundException("Project", demand.ProjectId);

        var workspace = project.Workspaces
            .FirstOrDefault(w => w.IsActive && w.Purpose == Domain.Projects.WorkspacePurpose.SourceReadOnly);

        if (workspace is null)
        {
            return await AbortAsync(
                execution, demand, agent,
                "O projeto não tem workspace de código-fonte ativo cadastrado. " +
                "Sem diretório autorizado não há o que investigar.",
                cancellationToken).ConfigureAwait(false);
        }

        var started = timeProvider.GetUtcNow();
        var stopwatch = Stopwatch.StartNew();

        var checkpoint = ExecutionCheckpoint.TryDeserialize(execution.CheckpointJson);
        var resuming = checkpoint is not null;

        if (!resuming)
        {
            var envelopeId = AgentPromptBuilder.NewEnvelopeId();

            checkpoint = new ExecutionCheckpoint
            {
                EnvelopeId = envelopeId,
                Messages =
                [
                    new CheckpointMessage("user", AgentPromptBuilder.BuildInitialPrompt(
                        BuildBriefing(demand, project, workspace.RootPath), envelopeId))
                ]
            };
        }

        execution.Start(started);
        execution.SaveCheckpoint(checkpoint!.Serialize(), started);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await auditTrail.RecordAsync(AuditLog.Create(
            started, AuditCategory.Agent,
            resuming ? "ExecutionResumed" : "ExecutionStarted",
            AuditOutcome.Succeeded, AuditActorType.System, null,
            subjectType: nameof(Demand), subjectId: demand.Id.ToString(),
            detail: resuming
                ? $"Execução retomada do checkpoint, com {execution.IterationCount} iteração(ões) " +
                  $"e {checkpoint.ToolCallsMade} chamada(s) de ferramenta já realizadas."
                : $"Execução iniciada para o agente '{agent.Name}'.",
            correlationId: execution.Id.ToString("N")),
            cancellationToken).ConfigureAwait(false);

        var tools = toolRegistry.DescriptorsFor([.. agent.Permissions.Select(p => p.Kind)]);

        var systemPrompt = AgentPromptBuilder.BuildSystemPrompt(
            agent.Configuration.SystemInstructions, tools, checkpoint.EnvelopeId);

        var limits = agent.Configuration;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 1. Cancelamento pedido pela plataforma.
            //
            // A consulta ignora o rastreador: recarregar a entidade devolveria a
            // instância desta unidade de trabalho, que não vê um cancelamento
            // gravado por outra — e o pedido passaria em branco.
            if (await executions.IsCancellationRequestedAsync(executionId, cancellationToken)
                    .ConfigureAwait(false))
            {
                return await FinishAsync(
                    execution, demand, agent, checkpoint, ExecutionStatus.Cancelled,
                    "Execução cancelada a pedido.", null, cancellationToken).ConfigureAwait(false);
            }

            // 2. Teto de iterações.
            if (execution.IterationCount >= limits.MaxIterationsPerExecution)
            {
                return await FinishAsync(
                    execution, demand, agent, checkpoint, ExecutionStatus.Failed,
                    $"Teto de {limits.MaxIterationsPerExecution} iterações atingido sem conclusão.",
                    DemandStatus.Blocked, cancellationToken).ConfigureAwait(false);
            }

            // 3. Timeout global.
            if (stopwatch.Elapsed > limits.ExecutionTimeout)
            {
                return await FinishAsync(
                    execution, demand, agent, checkpoint, ExecutionStatus.TimedOut,
                    $"Timeout de {limits.ExecutionTimeout} excedido.",
                    DemandStatus.Blocked, cancellationToken).ConfigureAwait(false);
            }

            // 4. Decisão do modelo.
            var lastMessage = checkpoint.Messages[^1];

            AiStructuredResult<AgentDecision> decision;

            try
            {
                decision = await ai.CompleteAsync(new AiStructuredRequest<AgentDecision>
                {
                    DemandId = demand.Id,
                    AgentId = agent.Id,
                    ExecutionId = execution.Id,
                    Provider = agent.ModelConfiguration.Provider,
                    ModelId = agent.ModelConfiguration.PrimaryModelId,
                    SystemInstructions = systemPrompt,
                    Prompt = lastMessage.Content,
                    PriorMessages = [.. checkpoint.ToAiMessages().SkipLast(1)],
                    MaxOutputTokens = agent.ModelConfiguration.MaxOutputTokens,
                    ReasoningEffort = agent.ModelConfiguration.ReasoningEffort,
                    Schema = new AiJsonSchema("agent_decision", AgentSchemas.Decision),
                    Validate = ValidateDecision
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (AiBudgetExceededException ex)
            {
                return await FinishAsync(
                    execution, demand, agent, checkpoint, ExecutionStatus.BudgetExceeded,
                    ex.Message, DemandStatus.Blocked, cancellationToken).ConfigureAwait(false);
            }

            execution.RegisterModelCall(
                decision.TotalUsage.InputTokens, decision.TotalUsage.OutputTokens,
                decision.TotalUsage.CachedInputTokens, decision.TotalCost);

            var step = AgentExecutionStep.Create(
                execution.Id, execution.IterationCount + 1, ExecutionStepKind.Decision,
                timeProvider.GetUtcNow(), lastMessage.Content);

            if (!decision.Succeeded || decision.Value is null)
            {
                step.CompleteFailure(timeProvider.GetUtcNow(),
                    decision.FailureReason ?? "O modelo não produziu decisão conforme.");
                execution.AddStep(step);

                return await FinishAsync(
                    execution, demand, agent, checkpoint, ExecutionStatus.Failed,
                    decision.FailureReason ?? "O modelo não produziu decisão conforme.",
                    DemandStatus.Blocked, cancellationToken).ConfigureAwait(false);
            }

            var action = decision.Value.Action;

            step.CompleteSuccess(
                timeProvider.GetUtcNow(),
                $"{action.Kind}: {action.Tool ?? action.Reason ?? "—"} | {decision.Value.Reasoning}",
                decision.TotalUsage.InputTokens, decision.TotalUsage.OutputTokens, decision.TotalCost);

            execution.AddStep(step);

            checkpoint = checkpoint with
            {
                Messages = [.. checkpoint.Messages,
                    new CheckpointMessage("assistant", JsonSerializer.Serialize(decision.Value, JsonOptions))]
            };

            // 6. Executar a ação.
            switch (action.Kind)
            {
                case AgentActionKind.ToolCall:
                {
                    var (continuation, failure) = await RunToolAsync(
                        execution, demand, agent, workspace.RootPath, checkpoint, action,
                        cancellationToken).ConfigureAwait(false);

                    if (failure is not null)
                    {
                        return await FinishAsync(
                            execution, demand, agent, checkpoint, ExecutionStatus.Failed,
                            failure, DemandStatus.Blocked, cancellationToken).ConfigureAwait(false);
                    }

                    checkpoint = continuation!;
                    break;
                }

                case AgentActionKind.Conclude:
                    return await ConcludeAsync(
                        execution, demand, agent, workspace.RootPath, checkpoint, systemPrompt,
                        cancellationToken).ConfigureAwait(false);

                case AgentActionKind.RequestInformation:
                    return await FinishAsync(
                        execution, demand, agent, checkpoint, ExecutionStatus.Completed,
                        action.Reason ?? "O agente pediu informação adicional.",
                        DemandStatus.AwaitingInformation, cancellationToken).ConfigureAwait(false);

                case AgentActionKind.Abort:
                default:
                    return await FinishAsync(
                        execution, demand, agent, checkpoint, ExecutionStatus.Failed,
                        action.Reason ?? "O agente abortou a análise.",
                        DemandStatus.Blocked, cancellationToken).ConfigureAwait(false);
            }

            // 7. Checkpoint depois de cada iteração completa.
            execution.SaveCheckpoint(checkpoint.Serialize(), timeProvider.GetUtcNow());
            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<(ExecutionCheckpoint? Checkpoint, string? Failure)> RunToolAsync(
        AgentExecution execution,
        Demand demand,
        Agent agent,
        string workspaceRoot,
        ExecutionCheckpoint checkpoint,
        AgentAction action,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(action.Tool))
        {
            return (null, "O modelo pediu 'ToolCall' sem informar a ferramenta.");
        }

        var parameters = string.IsNullOrWhiteSpace(action.Parameters) ? "{}" : action.Parameters;
        var signature = $"{action.Tool}|{parameters}";

        // Detecção de repetição: a mesma ferramenta com os mesmos parâmetros, em
        // sequência, não muda o estado e não vai mudar na próxima.
        var repeated = signature.Equals(checkpoint.LastToolSignature, StringComparison.Ordinal)
            ? checkpoint.RepeatedToolCalls + 1
            : 0;

        if (repeated >= MaxRepeatedToolCalls)
        {
            return (null,
                $"Laço detectado: '{action.Tool}' chamada {repeated + 1} vezes em sequência com os " +
                "mesmos parâmetros, sem mudança de estado. A execução foi interrompida para não " +
                "consumir orçamento sem progresso.");
        }

        var toolStep = AgentExecutionStep.Create(
            execution.Id, execution.IterationCount + 1, ExecutionStepKind.ToolCall,
            timeProvider.GetUtcNow(), signature);

        var result = await toolInvoker.InvokeAsync(
            action.Tool, parameters,
            new ToolCallContext
            {
                AgentId = agent.Id,
                DemandId = demand.Id,
                ExecutionId = execution.Id,
                WorkspaceRootPath = workspaceRoot,

                // Sprint 01: o workspace de código-fonte nunca aceita escrita (ADR-014).
                WorkspaceAllowsWrite = false
            },
            cancellationToken).ConfigureAwait(false);

        if (result.Status == ToolExecutionStatus.Succeeded || result.Status == ToolExecutionStatus.Truncated)
        {
            toolStep.CompleteSuccess(timeProvider.GetUtcNow(), result.ResultJson);
        }
        else
        {
            // Recusa e não-encontrado não falham a execução: o agente deve
            // replanejar. Só laço, limite e orçamento interrompem.
            toolStep.CompleteFailure(
                timeProvider.GetUtcNow(), $"{result.Status}: {result.Message ?? "sem mensagem"}");
        }

        execution.AddStep(toolStep);

        var filesRead = checkpoint.FilesRead
                        + (action.Tool.Equals("read_file", StringComparison.OrdinalIgnoreCase)
                           && result.Status == ToolExecutionStatus.Succeeded ? 1 : 0);

        return (checkpoint with
        {
            Messages = [.. checkpoint.Messages, new CheckpointMessage(
                "user",
                AgentPromptBuilder.BuildToolResultPrompt(action.Tool, result, checkpoint.EnvelopeId))],
            ToolCallsMade = checkpoint.ToolCallsMade + 1,
            FilesRead = filesRead,
            LastToolSignature = signature,
            RepeatedToolCalls = repeated
        }, null);
    }

    private async Task<AgentExecutionOutcome> ConcludeAsync(
        AgentExecution execution,
        Demand demand,
        Agent agent,
        string workspaceRoot,
        ExecutionCheckpoint checkpoint,
        string systemPrompt,
        CancellationToken cancellationToken)
    {
        AiStructuredResult<AgentAnalysisResult> analysis;

        try
        {
            analysis = await ai.CompleteAsync(new AiStructuredRequest<AgentAnalysisResult>
            {
                DemandId = demand.Id,
                AgentId = agent.Id,
                ExecutionId = execution.Id,
                Provider = agent.ModelConfiguration.Provider,
                ModelId = agent.ModelConfiguration.PrimaryModelId,
                SystemInstructions = systemPrompt,
                Prompt = AgentPromptBuilder.BuildAnalysisPrompt(
                    checkpoint.ToolCallsMade, checkpoint.FilesRead),
                PriorMessages = checkpoint.ToAiMessages(),
                MaxOutputTokens = agent.ModelConfiguration.MaxOutputTokens,
                ReasoningEffort = agent.ModelConfiguration.ReasoningEffort,
                Schema = new AiJsonSchema("demand_analysis", AgentSchemas.Analysis),

                // A validação é onde a análise inventada morre: cada arquivo
                // citado é verificado contra o disco.
                Validate = result => ValidateAnalysis(result, workspaceRoot, checkpoint.ToolCallsMade)
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (AiBudgetExceededException ex)
        {
            return await FinishAsync(
                execution, demand, agent, checkpoint, ExecutionStatus.BudgetExceeded,
                ex.Message, DemandStatus.Blocked, cancellationToken).ConfigureAwait(false);
        }

        execution.RegisterModelCall(
            analysis.TotalUsage.InputTokens, analysis.TotalUsage.OutputTokens,
            analysis.TotalUsage.CachedInputTokens, analysis.TotalCost);

        var step = AgentExecutionStep.Create(
            execution.Id, execution.IterationCount + 1, ExecutionStepKind.Analysis,
            timeProvider.GetUtcNow(), "Produção da análise técnica e da estimativa.");

        if (!analysis.Succeeded || analysis.Value is null)
        {
            var reason =
                $"{analysis.FailureReason ?? "A análise não ficou conforme."} " +
                $"Problemas: {string.Join(" | ", analysis.ValidationErrors)}";

            step.CompleteFailure(timeProvider.GetUtcNow(), reason);
            execution.AddStep(step);

            return await FinishAsync(
                execution, demand, agent, checkpoint, ExecutionStatus.Failed,
                reason, DemandStatus.Blocked, cancellationToken).ConfigureAwait(false);
        }

        var value = analysis.Value;
        var now = timeProvider.GetUtcNow();

        var persisted = DemandAnalysis.Create(
            demand.Id, agent.Id, value.Summary, value.InvestigationSummary, now,
            execution.Id, value.RequiresApproval);

        persisted.SetStructuredFindings(
            JsonSerializer.Serialize(value.AffectedObjects, JsonOptions),
            JsonSerializer.Serialize(value.Dependencies ?? [], JsonOptions),
            JsonSerializer.Serialize(value.ImplementationSteps, JsonOptions),
            JsonSerializer.Serialize(value.Risks ?? [], JsonOptions),
            JsonSerializer.Serialize(value.Assumptions ?? [], JsonOptions),
            JsonSerializer.Serialize(value.Blockers ?? [], JsonOptions),
            JsonSerializer.Serialize(value.OpenQuestions ?? [], JsonOptions),
            JsonSerializer.Serialize(value.SuspiciousContent ?? [], JsonOptions));

        var complexity = Enum.Parse<DemandComplexity>(value.Complexity, ignoreCase: true);

        var estimate = DemandEstimate.Create(
            persisted.Id, demand.Id, complexity,
            value.HumanEffortMinutesMin, value.HumanEffortMinutesMax,
            value.EstimatedAgentMinutesMin, value.EstimatedAgentMinutesMax,
            Enum.Parse<EstimateConfidence>(value.ConfidenceLevel, ignoreCase: true),
            now);

        // Tempo real do agente, medido. Não simulado (especificação, item 12).
        var elapsedMinutes = execution.StartedAt is { } startedAt
            ? (int)Math.Max(0, Math.Round((now - startedAt).TotalMinutes))
            : 0;

        estimate.RecordActualTimes(elapsedMinutes);
        persisted.SetEstimate(estimate);

        demand.AddAnalysis(persisted);
        demand.SetComplexity(complexity);

        step.CompleteSuccess(
            now,
            $"Análise com {value.AffectedObjects.Count} objeto(s) afetado(s), " +
            $"complexidade {complexity}, confiança {value.ConfidenceLevel}.",
            analysis.TotalUsage.InputTokens, analysis.TotalUsage.OutputTokens, analysis.TotalCost);

        execution.AddStep(step);

        if (value.SuspiciousContent is { Count: > 0 })
        {
            // Conteúdo suspeito encontrado em fonte é sinal de segurança, não
            // curiosidade: vai para a trilha com categoria própria.
            await auditTrail.RecordAsync(AuditLog.Create(
                now, AuditCategory.Security, "SuspiciousContentReported", AuditOutcome.Succeeded,
                AuditActorType.Agent, agent.Id.ToString(),
                subjectType: nameof(Demand), subjectId: demand.Id.ToString(),
                detail: $"{value.SuspiciousContent.Count} trecho(s) com aparência de instrução " +
                        $"dirigida ao modelo, relatado(s) e não executado(s): " +
                        string.Join(" | ", value.SuspiciousContent.Take(3)),
                correlationId: execution.Id.ToString("N")),
                cancellationToken).ConfigureAwait(false);
        }

        return await FinishAsync(
            execution, demand, agent, checkpoint, ExecutionStatus.Completed,
            $"Análise concluída. Estimativa humana: {value.HumanEffortMinutesMin}–" +
            $"{value.HumanEffortMinutesMax} min, confiança {value.ConfidenceLevel}.",
            DemandStatus.AwaitingApproval, cancellationToken, persisted.Id).ConfigureAwait(false);
    }

    /// <summary>
    /// Encerra a execução e move a demanda, quando houver transição.
    ///
    /// A demanda <b>nunca</b> vai para <see cref="DemandStatus.Completed"/> por
    /// aqui: o destino de uma análise bem-sucedida é
    /// <see cref="DemandStatus.AwaitingApproval"/>, e a máquina de estados
    /// recusaria qualquer outra coisa.
    /// </summary>
    private async Task<AgentExecutionOutcome> FinishAsync(
        AgentExecution execution,
        Demand demand,
        Agent agent,
        ExecutionCheckpoint checkpoint,
        ExecutionStatus status,
        string message,
        DemandStatus? demandStatus,
        CancellationToken cancellationToken,
        Guid? analysisId = null)
    {
        var now = timeProvider.GetUtcNow();

        execution.SaveCheckpoint(checkpoint.Serialize(), now);

        switch (status)
        {
            case ExecutionStatus.Completed:
                execution.Complete(now);
                break;
            case ExecutionStatus.Cancelled:
                execution.Cancel(now, message);
                break;
            case ExecutionStatus.BudgetExceeded:
                execution.MarkBudgetExceeded(now, message);
                break;
            case ExecutionStatus.TimedOut:
                execution.MarkTimedOut(now, message);
                break;
            default:
                execution.Fail(now, message);
                break;
        }

        if (demandStatus is { } target && demand.Status != target)
        {
            demand.TransitionTo(
                target, now, TransitionActor.Agent, agent.Id.ToString(), message, execution.Id);

            if (target == DemandStatus.Blocked)
            {
                agent.RegisterDemandBlocked();
            }
        }

        agent.SetStatus(AgentOperationalStatus.Available, now);

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Agent, $"Execution{status}",
            status == ExecutionStatus.Completed ? AuditOutcome.Succeeded : AuditOutcome.Failed,
            AuditActorType.Agent, agent.Id.ToString(),
            subjectType: nameof(Demand), subjectId: demand.Id.ToString(),
            detail: $"{message} Iterações: {execution.IterationCount}. " +
                    $"Chamadas ao modelo: {execution.ModelCallCount}. " +
                    $"Custo: {execution.TotalEstimatedCost.ToString("F6", CultureInfo.InvariantCulture)} " +
                    $"{execution.CostCurrency}.",
            correlationId: execution.Id.ToString("N")),
            cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return new AgentExecutionOutcome
        {
            Status = status,
            AnalysisId = analysisId,
            Iterations = execution.IterationCount,
            ToolCalls = checkpoint.ToolCallsMade,
            TotalCost = execution.TotalEstimatedCost,
            Message = message,
            DemandStatus = demand.Status
        };
    }

    private async Task<AgentExecutionOutcome> AbortAsync(
        AgentExecution execution, Demand demand, Agent agent, string message,
        CancellationToken cancellationToken)
    {
        var checkpoint = new ExecutionCheckpoint
        {
            EnvelopeId = AgentPromptBuilder.NewEnvelopeId(),
            Messages = []
        };

        return await FinishAsync(
            execution, demand, agent, checkpoint, ExecutionStatus.Failed, message,
            DemandStatus.Blocked, cancellationToken).ConfigureAwait(false);
    }

    private static DemandBriefing BuildBriefing(
        Demand demand, Domain.Projects.Project project, string workspaceRoot) => new()
    {
        Title = demand.Title,
        Description = demand.Description,
        AcceptanceCriteria = demand.AcceptanceCriteria,
        Type = demand.Type.ToString(),
        Priority = demand.Priority.ToString(),
        ProjectName = project.Name,
        ProjectKind = project.Kind.ToString(),
        WorkspaceRootPath = workspaceRoot
    };

    private static List<string> ValidateDecision(AgentDecision decision)
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(decision.Reasoning))
        {
            problems.Add("'reasoning' não pode ser vazio: é o registro de por que você decidiu isso.");
        }

        if (decision.Action.Kind == AgentActionKind.ToolCall
            && string.IsNullOrWhiteSpace(decision.Action.Tool))
        {
            problems.Add("Ação 'ToolCall' exige o campo 'tool' com o nome da ferramenta.");
        }

        if (decision.Action.Kind is AgentActionKind.RequestInformation or AgentActionKind.Abort
            && string.IsNullOrWhiteSpace(decision.Action.Reason))
        {
            problems.Add($"Ação '{decision.Action.Kind}' exige 'reason' explicando o motivo.");
        }

        return problems;
    }

    /// <summary>
    /// Valida a análise.
    ///
    /// É aqui que uma análise inventada é recusada: cada arquivo citado em
    /// <c>affectedObjects</c> é resolvido pelo path jail e verificado no disco.
    /// Sem isso, nada impediria o modelo de citar um objeto plausível que não
    /// existe — e uma estimativa confiante e errada é aprovada, enquanto uma
    /// ausência de estimativa é investigada.
    /// </summary>
    private List<string> ValidateAnalysis(
        AgentAnalysisResult analysis, string workspaceRoot, int toolCallsMade)
    {
        var problems = new List<string>();

        if (toolCallsMade == 0)
        {
            problems.Add(
                "Nenhuma ferramenta foi usada nesta execução. Análise sem investigação não é análise.");
        }

        if (analysis.InvestigationSummary.Trim().Length < 20)
        {
            problems.Add(
                "'investigationSummary' precisa descrever o que foi investigado, com números.");
        }

        if (analysis.AffectedObjects.Count == 0)
        {
            problems.Add(
                "'affectedObjects' está vazio. Se a demanda não afeta nenhum objeto, use 'Abort' " +
                "ou 'RequestInformation' em vez de concluir.");
        }

        foreach (var affected in analysis.AffectedObjects)
        {
            if (!fileValidator.FileExists(workspaceRoot, affected.File, out var error))
            {
                problems.Add(
                    $"O arquivo '{affected.File}', citado para o objeto '{affected.Name}', " +
                    $"não foi aceito: {error} Cite apenas arquivos que você leu ou localizou.");
            }
        }

        if (analysis.HumanEffortMinutesMax < analysis.HumanEffortMinutesMin)
        {
            problems.Add("'humanEffortMinutesMax' não pode ser menor que o mínimo.");
        }

        if (analysis.EstimatedAgentMinutesMax < analysis.EstimatedAgentMinutesMin)
        {
            problems.Add("'estimatedAgentMinutesMax' não pode ser menor que o mínimo.");
        }

        if (analysis.ImplementationSteps.Count == 0)
        {
            problems.Add("'implementationSteps' está vazio: uma estimativa precisa de um plano.");
        }

        if (!analysis.RequiresApproval)
        {
            problems.Add(
                "'requiresApproval' precisa ser true: nenhuma demanda segue para desenvolvimento " +
                "sem aprovação humana.");
        }

        if (string.Equals(analysis.Complexity, "Unknown", StringComparison.OrdinalIgnoreCase))
        {
            problems.Add(
                "'complexity' não aceita 'Unknown'. Se a complexidade é desconhecida, a " +
                "investigação não foi suficiente para estimar.");
        }

        return problems;
    }
}
