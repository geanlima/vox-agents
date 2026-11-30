using System.Text.Json;
using VoxAgents.Domain.Demands;
using VoxAgents.Domain.Executions;

namespace VoxAgents.Application.Demands;

/// <summary>Estimativa devolvida pela API, em intervalos (ADR-021).</summary>
public sealed record EstimateResponse(
    DemandComplexity Complexity,
    int HumanEffortMinutesMin,
    int HumanEffortMinutesMax,
    int EstimatedAgentMinutesMin,
    int EstimatedAgentMinutesMax,
    EstimateConfidence ConfidenceLevel,
    int? ActualAgentMinutes,
    bool? AgentTimeWithinEstimate);

/// <summary>Um passo da execução, para auditoria humana.</summary>
public sealed record ExecutionStepResponse(
    int Sequence,
    ExecutionStepKind Kind,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    bool Succeeded,
    string? OutputPreview,
    string? FailureReason,
    long InputTokens,
    long OutputTokens,
    decimal EstimatedCost);

/// <summary>Chamada de ferramenta, para provar que a investigação aconteceu.</summary>
public sealed record ToolExecutionResponse(
    string ToolName,
    ToolExecutionStatus Status,
    DateTimeOffset OccurredAt,
    int DurationMs,
    bool IsWriteOperation,
    string? ParametersJson,
    string? Message);

/// <summary>Custo de uma execução.</summary>
public sealed record ExecutionCostResponse(
    int ModelCalls,
    long InputTokens,
    long OutputTokens,
    long CachedInputTokens,
    decimal EstimatedCost,
    string Currency);

/// <summary>
/// Análise técnica com tudo que a torna verificável.
///
/// As listas vêm como JSON cru de propósito: o formato é o que o agente produziu,
/// e reempacotá-lo em tipos da API criaria um lugar onde o conteúdo gravado e o
/// conteúdo devolvido podem divergir.
/// </summary>
public sealed record DemandAnalysisResponse(
    Guid Id,
    Guid DemandId,
    Guid AgentId,
    Guid? ExecutionId,
    DateTimeOffset CreatedAt,
    string Summary,
    string InvestigationSummary,
    JsonElement AffectedObjects,
    JsonElement Dependencies,
    JsonElement ImplementationSteps,
    JsonElement Risks,
    JsonElement Assumptions,
    JsonElement Blockers,
    JsonElement OpenQuestions,
    JsonElement SuspiciousContent,
    bool RequiresApproval,
    EstimateResponse? Estimate,
    IReadOnlyList<ExecutionStepResponse> Steps,
    IReadOnlyList<ToolExecutionResponse> ToolExecutions,
    ExecutionCostResponse? Cost);

/// <summary>Resumo do que a consulta de análise devolve para uma demanda.</summary>
public sealed record DemandAnalysisListResponse(
    Guid DemandId,
    DemandStatus Status,
    bool IsApproved,
    int AnalysisCount,
    IReadOnlyList<DemandAnalysisResponse> Analyses);

/// <summary>Pedido de início de execução de agente sobre uma demanda.</summary>
public sealed record StartExecutionRequest(string? Objective = null);

/// <summary>Resultado do início de uma execução.</summary>
public sealed record StartExecutionResponse(
    Guid ExecutionId,
    ExecutionStatus Status,
    DemandStatus DemandStatus,
    Guid? AnalysisId,
    int Iterations,
    int ToolCalls,
    decimal TotalCost,
    string? Message);
