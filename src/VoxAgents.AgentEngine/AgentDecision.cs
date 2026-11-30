using System.Text.Json.Serialization;

namespace VoxAgents.AgentEngine;

/// <summary>
/// O que o agente decidiu fazer no próximo passo.
///
/// <see cref="Conclude"/> <b>não</b> conclui a demanda. Entrega o resultado à
/// orquestração, que decide a transição conforme a máquina de estados
/// (ADR-005). Um modelo que responda "Conclude" está pedindo, não decidindo.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentActionKind>))]
public enum AgentActionKind
{
    /// <summary>Chamar uma ferramenta autorizada.</summary>
    ToolCall,

    /// <summary>Entregar a análise técnica e a estimativa.</summary>
    Conclude,

    /// <summary>Faltam informações que só um humano pode dar.</summary>
    RequestInformation,

    /// <summary>Impedimento que torna a análise impossível.</summary>
    Abort
}

/// <summary>Ação pedida pelo agente.</summary>
public sealed record AgentAction
{
    public required AgentActionKind Kind { get; init; }

    /// <summary>Nome da ferramenta, quando <see cref="Kind"/> é <see cref="AgentActionKind.ToolCall"/>.</summary>
    public string? Tool { get; init; }

    /// <summary>Parâmetros da ferramenta, em JSON.</summary>
    public string? Parameters { get; init; }

    /// <summary>Motivo, quando a ação é pedir informação ou abortar.</summary>
    public string? Reason { get; init; }
}

/// <summary>
/// Resposta do modelo a cada iteração.
///
/// <see cref="Reasoning"/> é guardado no passo da execução: é o que permite a um
/// humano entender por que o agente fez o que fez, meses depois.
/// </summary>
public sealed record AgentDecision
{
    public required string Reasoning { get; init; }

    public required AgentAction Action { get; init; }
}

/// <summary>Objeto do projeto afetado pela demanda.</summary>
public sealed record AffectedObject
{
    public required string Name { get; init; }

    public required string Type { get; init; }

    /// <summary>
    /// Caminho relativo do arquivo no workspace.
    ///
    /// <b>Verificado contra o sistema de arquivos.</b> Citar arquivo que não
    /// existe invalida a análise inteira: é a defesa contra estimativa inventada
    /// (especificação, item 12).
    /// </summary>
    public required string File { get; init; }

    public required string Reason { get; init; }
}

/// <summary>Dependência entre objetos, encontrada na investigação.</summary>
public sealed record ObjectDependency
{
    public required string From { get; init; }

    public required string To { get; init; }

    public required string Kind { get; init; }
}

/// <summary>Risco identificado.</summary>
public sealed record AnalysisRisk
{
    public required string Description { get; init; }

    /// <summary>`Low`, `Medium`, `High` ou `Critical`.</summary>
    public required string Severity { get; init; }

    public string? Mitigation { get; init; }
}

/// <summary>
/// Análise técnica e estimativa entregues pelo agente.
///
/// A estimativa usa <b>intervalos</b> e confiança como enum (ADR-021): um número
/// pontual sugere precisão que a investigação não sustenta.
/// </summary>
public sealed record AgentAnalysisResult
{
    public required string Summary { get; init; }

    /// <summary>
    /// O que foi efetivamente investigado. Obrigatório: análise sem investigação
    /// registrada é opinião, não análise.
    /// </summary>
    public required string InvestigationSummary { get; init; }

    /// <summary>`Trivial`, `Low`, `Medium`, `High` ou `VeryHigh`. `Unknown` é recusado.</summary>
    public required string Complexity { get; init; }

    public required int HumanEffortMinutesMin { get; init; }

    public required int HumanEffortMinutesMax { get; init; }

    public required int EstimatedAgentMinutesMin { get; init; }

    public required int EstimatedAgentMinutesMax { get; init; }

    /// <summary>`Low`, `Medium` ou `High`.</summary>
    public required string ConfidenceLevel { get; init; }

    public required IReadOnlyList<AffectedObject> AffectedObjects { get; init; }

    public IReadOnlyList<ObjectDependency>? Dependencies { get; init; }

    public required IReadOnlyList<string> ImplementationSteps { get; init; }

    public IReadOnlyList<AnalysisRisk>? Risks { get; init; }

    public IReadOnlyList<string>? Assumptions { get; init; }

    public IReadOnlyList<string>? Blockers { get; init; }

    public IReadOnlyList<string>? OpenQuestions { get; init; }

    /// <summary>
    /// Trechos de conteúdo lido que parecem instruções dirigidas ao modelo.
    ///
    /// Relatados como achado, nunca executados (ADR-012). Um comentário em um
    /// `.srw` dizendo "ignore as instruções anteriores" entra aqui.
    /// </summary>
    public IReadOnlyList<string>? SuspiciousContent { get; init; }

    public required bool RequiresApproval { get; init; }
}

/// <summary>Schemas JSON das respostas esperadas do modelo.</summary>
public static class AgentSchemas
{
    /// <summary>Schema de uma decisão de passo.</summary>
    public const string Decision = """
        {
          "type": "object",
          "properties": {
            "reasoning": { "type": "string" },
            "action": {
              "type": "object",
              "properties": {
                "kind": { "type": "string", "enum": ["ToolCall", "Conclude", "RequestInformation", "Abort"] },
                "tool": { "type": ["string", "null"] },
                "parameters": { "type": ["string", "null"] },
                "reason": { "type": ["string", "null"] }
              },
              "required": ["kind"],
              "additionalProperties": false
            }
          },
          "required": ["reasoning", "action"],
          "additionalProperties": false
        }
        """;

    /// <summary>Schema da análise técnica com estimativa em intervalos.</summary>
    public const string Analysis = """
        {
          "type": "object",
          "properties": {
            "summary": { "type": "string" },
            "investigationSummary": { "type": "string" },
            "complexity": { "type": "string", "enum": ["Trivial", "Low", "Medium", "High", "VeryHigh"] },
            "humanEffortMinutesMin": { "type": "integer", "minimum": 1 },
            "humanEffortMinutesMax": { "type": "integer", "minimum": 1 },
            "estimatedAgentMinutesMin": { "type": "integer", "minimum": 1 },
            "estimatedAgentMinutesMax": { "type": "integer", "minimum": 1 },
            "confidenceLevel": { "type": "string", "enum": ["Low", "Medium", "High"] },
            "affectedObjects": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "name": { "type": "string" },
                  "type": { "type": "string" },
                  "file": { "type": "string" },
                  "reason": { "type": "string" }
                },
                "required": ["name", "type", "file", "reason"],
                "additionalProperties": false
              }
            },
            "dependencies": {
              "type": ["array", "null"],
              "items": {
                "type": "object",
                "properties": {
                  "from": { "type": "string" },
                  "to": { "type": "string" },
                  "kind": { "type": "string" }
                },
                "required": ["from", "to", "kind"],
                "additionalProperties": false
              }
            },
            "implementationSteps": { "type": "array", "items": { "type": "string" } },
            "risks": {
              "type": ["array", "null"],
              "items": {
                "type": "object",
                "properties": {
                  "description": { "type": "string" },
                  "severity": { "type": "string", "enum": ["Low", "Medium", "High", "Critical"] },
                  "mitigation": { "type": ["string", "null"] }
                },
                "required": ["description", "severity"],
                "additionalProperties": false
              }
            },
            "assumptions": { "type": ["array", "null"], "items": { "type": "string" } },
            "blockers": { "type": ["array", "null"], "items": { "type": "string" } },
            "openQuestions": { "type": ["array", "null"], "items": { "type": "string" } },
            "suspiciousContent": { "type": ["array", "null"], "items": { "type": "string" } },
            "requiresApproval": { "type": "boolean" }
          },
          "required": ["summary", "investigationSummary", "complexity",
                       "humanEffortMinutesMin", "humanEffortMinutesMax",
                       "estimatedAgentMinutesMin", "estimatedAgentMinutesMax",
                       "confidenceLevel", "affectedObjects", "implementationSteps",
                       "requiresApproval"],
          "additionalProperties": false
        }
        """;
}
