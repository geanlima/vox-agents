using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Executions;

namespace VoxAgents.Application.Tools;

/// <summary>
/// Política de aprovação de uma ferramenta.
///
/// <see cref="HumanApproval"/> não é usada na Sprint 01, porque nenhuma
/// ferramenta de escrita está registrada (ADR-014). Existe no contrato desde já
/// para que acrescentar uma ferramenta de escrita na Sprint 02 seja declarar uma
/// política, não inventar o conceito.
/// </summary>
public enum ToolApprovalPolicy
{
    /// <summary>Executa sem aprovação, desde que a permissão esteja concedida.</summary>
    None,

    /// <summary>Exige aprovação humana registrada antes de cada execução.</summary>
    HumanApproval
}

/// <summary>Quanto do resultado de uma ferramenta vai para a auditoria.</summary>
public enum ToolAuditPolicy
{
    /// <summary>Parâmetros e um recorte do resultado.</summary>
    ParametersAndResultPreview,

    /// <summary>
    /// Apenas os parâmetros. Para ferramentas cujo resultado é volumoso ou pode
    /// conter conteúdo de código do cliente.
    /// </summary>
    ParametersOnly
}

/// <summary>
/// Descrição de uma ferramenta.
///
/// Os campos vêm da especificação (item 13) e cada um tem consequência de
/// execução, não é metadado decorativo: <see cref="RequiredPermission"/> é
/// verificada a cada chamada, <see cref="Timeout"/> cancela, e
/// <see cref="IsWriteOperation"/> é o que torna "nenhuma ferramenta de escrita
/// registrada" uma afirmação verificável.
/// </summary>
public sealed record ToolDescriptor
{
    /// <summary>Identificador estável, usado pelo modelo para chamar a ferramenta.</summary>
    public required string Name { get; init; }

    /// <summary>Descrição em linguagem natural, enviada ao modelo.</summary>
    public required string Description { get; init; }

    public required string Category { get; init; }

    /// <summary>Schema JSON dos parâmetros de entrada.</summary>
    public required string InputSchemaJson { get; init; }

    /// <summary>
    /// Schema JSON do resultado. Exigido pela especificação e útil de verdade:
    /// é o que permite ao motor validar a saída de uma ferramenta antes de
    /// devolvê-la ao modelo.
    /// </summary>
    public required string OutputSchemaJson { get; init; }

    public required AgentPermissionKind RequiredPermission { get; init; }

    public required bool IsWriteOperation { get; init; }

    public ToolApprovalPolicy ApprovalPolicy { get; init; } = ToolApprovalPolicy.None;

    public ToolAuditPolicy AuditPolicy { get; init; } = ToolAuditPolicy.ParametersAndResultPreview;

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(60);
}

/// <summary>
/// Contexto de uma chamada de ferramenta.
///
/// O workspace vem daqui, não dos parâmetros da ferramenta: se o modelo pudesse
/// escolher o workspace, o path jail não isolaria nada.
/// </summary>
public sealed record ToolCallContext
{
    public required Guid AgentId { get; init; }

    public required Guid DemandId { get; init; }

    public required Guid ExecutionId { get; init; }

    /// <summary>Raiz autorizada, já canonicalizada. Limite absoluto da operação.</summary>
    public required string WorkspaceRootPath { get; init; }

    /// <summary>Escrita permitida neste workspace. Derivado da finalidade dele.</summary>
    public required bool WorkspaceAllowsWrite { get; init; }

    public long? StepId { get; init; }
}

/// <summary>
/// Resultado de uma ferramenta.
///
/// <see cref="ToolExecutionStatus.Denied"/> é distinto de
/// <see cref="ToolExecutionStatus.Failed"/>: o modelo precisa entender que não
/// tem permissão, e não que houve erro — diante de erro ele tenta de novo.
/// </summary>
public sealed record ToolResult
{
    public required ToolExecutionStatus Status { get; init; }

    /// <summary>Resultado em JSON, conforme o schema de saída da ferramenta.</summary>
    public string? ResultJson { get; init; }

    /// <summary>Mensagem para o modelo. Em recusa, explica o que falta.</summary>
    public string? Message { get; init; }

    /// <summary>True se o conteúdo foi cortado por limite.</summary>
    public bool Truncated { get; init; }

    public static ToolResult Success(string resultJson, bool truncated = false) => new()
    {
        Status = truncated ? ToolExecutionStatus.Truncated : ToolExecutionStatus.Succeeded,
        ResultJson = resultJson,
        Truncated = truncated
    };

    public static ToolResult Denied(string message) => new()
    {
        Status = ToolExecutionStatus.Denied,
        Message = message
    };

    public static ToolResult NotFound(string message) => new()
    {
        Status = ToolExecutionStatus.NotFound,
        Message = message
    };

    public static ToolResult Failed(string message) => new()
    {
        Status = ToolExecutionStatus.Failed,
        Message = message
    };
}

/// <summary>
/// Uma capacidade concreta que um agente pode invocar.
///
/// A ferramenta <b>não</b> verifica permissão nem audita: isso é do invocador
/// (<see cref="IAgentToolInvoker"/>). Deixar cada ferramenta responsável pela
/// própria autorização garantiria que, mais cedo ou mais tarde, uma delas
/// esqueceria.
/// </summary>
public interface IAgentTool
{
    ToolDescriptor Descriptor { get; }

    Task<ToolResult> ExecuteAsync(
        string parametersJson,
        ToolCallContext context,
        CancellationToken cancellationToken = default);
}

/// <summary>Catálogo de ferramentas.</summary>
public interface IToolRegistry
{
    IReadOnlyCollection<ToolDescriptor> Descriptors { get; }

    bool TryGet(string name, out IAgentTool tool);

    /// <summary>
    /// Ferramentas que um agente pode usar, considerando as permissões dele.
    ///
    /// É esta lista que vai no prompt: oferecer ao modelo uma ferramenta que ele
    /// não pode usar gera tentativa, recusa e custo, sem nenhum ganho.
    /// </summary>
    IReadOnlyCollection<ToolDescriptor> DescriptorsFor(
        IReadOnlyCollection<AgentPermissionKind> grantedPermissions);
}

/// <summary>
/// Executa uma ferramenta passando pelo portão de autorização e auditoria.
///
/// Único caminho de execução. A ordem é fixa: resolver no catálogo, verificar
/// permissão, verificar política de aprovação, verificar escrita contra o
/// workspace, executar com timeout, auditar — <b>sempre</b>, inclusive em recusa.
/// </summary>
public interface IAgentToolInvoker
{
    Task<ToolResult> InvokeAsync(
        string toolName,
        string parametersJson,
        ToolCallContext context,
        CancellationToken cancellationToken = default);
}

/// <summary>Registro da execução de uma ferramenta.</summary>
public interface IToolExecutionJournal
{
    void Add(AgentToolExecution execution);
}
