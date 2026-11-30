using System.Diagnostics;
using VoxAgents.Application.Abstractions;
using VoxAgents.Application.Tools;
using VoxAgents.Domain.Auditing;
using VoxAgents.Domain.Executions;
using VoxAgents.Infrastructure.Persistence;

namespace VoxAgents.Infrastructure.Tools;

/// <summary>Grava a execução de uma ferramenta na unidade de trabalho corrente.</summary>
internal sealed class ToolExecutionJournal(VoxAgentsDbContext dbContext) : IToolExecutionJournal
{
    public void Add(AgentToolExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        dbContext.AgentToolExecutions.Add(execution);
    }
}

/// <summary>
/// Portão único de execução de ferramentas.
///
/// A ordem é fixa e nenhuma etapa é opcional:
///
/// <list type="number">
///   <item>resolver no catálogo;</item>
///   <item>verificar a permissão <b>no banco</b>, não no que o agente afirma;</item>
///   <item>recusar política de aprovação não implementada, em vez de ignorá-la;</item>
///   <item>recusar escrita em workspace somente leitura;</item>
///   <item>executar com timeout;</item>
///   <item>auditar — <b>sempre</b>, inclusive em recusa.</item>
/// </list>
///
/// A permissão é lida do banco a cada chamada. Isso custa uma consulta por
/// invocação, e é deliberado: é o que garante que revogar uma permissão tenha
/// efeito imediato, e que nenhuma instrução dada ao modelo possa contornar a
/// verificação (especificação, item 18, regra 15). Cache entra se e quando a
/// medição mostrar que vale — e com invalidação explícita na revogação.
/// </summary>
internal sealed class AgentToolInvoker(
    IToolRegistry registry,
    IAgentRepository agents,
    IToolExecutionJournal journal,
    IAuditTrail auditTrail,
    TimeProvider timeProvider) : IAgentToolInvoker
{
    public async Task<ToolResult> InvokeAsync(
        string toolName,
        string parametersJson,
        ToolCallContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var stopwatch = Stopwatch.StartNew();

        if (!registry.TryGet(toolName, out var tool))
        {
            var available = string.Join(", ", registry.Descriptors.Select(d => d.Name));

            var result = ToolResult.NotFound(
                $"A ferramenta '{toolName}' não existe. Disponíveis: {available}.");

            await RecordAsync(
                context, toolName ?? "(vazio)", parametersJson, result,
                stopwatch.Elapsed, isWrite: false, auditPolicy: ToolAuditPolicy.ParametersOnly,
                cancellationToken).ConfigureAwait(false);

            return result;
        }

        var descriptor = tool.Descriptor;

        var agent = await agents.FindByIdAsync(context.AgentId, cancellationToken)
            .ConfigureAwait(false);

        if (agent is null)
        {
            var result = ToolResult.Denied(
                $"O agente {context.AgentId} não foi encontrado. " +
                "Sem permissões conhecidas, nenhuma ferramenta é executada.");

            await RecordAsync(context, descriptor.Name, parametersJson, result,
                stopwatch.Elapsed, descriptor.IsWriteOperation, descriptor.AuditPolicy,
                cancellationToken).ConfigureAwait(false);

            return result;
        }

        if (!agent.HasPermission(descriptor.RequiredPermission))
        {
            var result = ToolResult.Denied(
                $"O agente '{agent.Name}' não tem a permissão '{descriptor.RequiredPermission}', " +
                $"exigida por '{descriptor.Name}'. Permissão é concedida pelo gestor humano; " +
                "não existe ferramenta que conceda permissão.");

            await RecordAsync(context, descriptor.Name, parametersJson, result,
                stopwatch.Elapsed, descriptor.IsWriteOperation, descriptor.AuditPolicy,
                cancellationToken).ConfigureAwait(false);

            return result;
        }

        if (descriptor.ApprovalPolicy == ToolApprovalPolicy.HumanApproval)
        {
            // Falha alta em vez de executar sem a aprovação que a política exige.
            var result = ToolResult.Denied(
                $"'{descriptor.Name}' exige aprovação humana por execução, e esse fluxo " +
                "ainda não está implementado (Sprint 02). A ferramenta não foi executada.");

            await RecordAsync(context, descriptor.Name, parametersJson, result,
                stopwatch.Elapsed, descriptor.IsWriteOperation, descriptor.AuditPolicy,
                cancellationToken).ConfigureAwait(false);

            return result;
        }

        if (descriptor.IsWriteOperation && !context.WorkspaceAllowsWrite)
        {
            var result = ToolResult.Denied(
                $"'{descriptor.Name}' é operação de escrita, e o workspace é somente leitura. " +
                "Na Sprint 01 nenhum workspace de código-fonte aceita escrita (ADR-014).");

            await RecordAsync(context, descriptor.Name, parametersJson, result,
                stopwatch.Elapsed, isWrite: true, descriptor.AuditPolicy,
                cancellationToken).ConfigureAwait(false);

            return result;
        }

        ToolResult execution;

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(descriptor.Timeout);

        try
        {
            execution = await tool
                .ExecuteAsync(parametersJson, context, timeoutSource.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            execution = new ToolResult
            {
                Status = ToolExecutionStatus.TimedOut,
                Message = $"'{descriptor.Name}' excedeu o timeout de {descriptor.Timeout}."
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Uma ferramenta que lança não derruba a execução do agente: o erro
            // é devolvido como resultado para que o motor possa replanejar.
            execution = ToolResult.Failed(
                $"'{descriptor.Name}' falhou ({ex.GetType().Name}). Consulte os logs da aplicação.");
        }

        stopwatch.Stop();

        await RecordAsync(context, descriptor.Name, parametersJson, execution,
            stopwatch.Elapsed, descriptor.IsWriteOperation, descriptor.AuditPolicy,
            cancellationToken).ConfigureAwait(false);

        return execution;
    }

    private async Task RecordAsync(
        ToolCallContext context,
        string toolName,
        string parametersJson,
        ToolResult result,
        TimeSpan duration,
        bool isWrite,
        ToolAuditPolicy auditPolicy,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var durationMs = (int)Math.Min(int.MaxValue, duration.TotalMilliseconds);

        var resultPreview = auditPolicy == ToolAuditPolicy.ParametersAndResultPreview
            ? result.ResultJson
            : null;

        journal.Add(AgentToolExecution.Create(
            context.ExecutionId,
            context.AgentId,
            context.DemandId,
            toolName,
            result.Status,
            now,
            durationMs,
            isWrite,
            context.StepId,
            parametersJson,
            resultPreview,
            result.Message));

        // Recusa vai também para a trilha de auditoria transversal, com categoria
        // de segurança: é lá que se procura tentativa de acesso indevido.
        if (result.Status == ToolExecutionStatus.Denied)
        {
            await auditTrail.RecordAsync(AuditLog.Create(
                now, AuditCategory.Security, "ToolExecutionDenied", AuditOutcome.Denied,
                AuditActorType.Agent, context.AgentId.ToString(),
                subjectType: "Demand", subjectId: context.DemandId.ToString(),
                detail: $"Ferramenta '{toolName}' recusada. {result.Message}",
                correlationId: context.ExecutionId.ToString("N")),
                cancellationToken).ConfigureAwait(false);
        }
    }
}
