using System.Diagnostics.CodeAnalysis;
using VoxAgents.Domain.Executions;

namespace VoxAgents.Application.Abstractions;

/// <summary>Acesso às execuções de agente.</summary>
public interface IAgentExecutionRepository
{
    Task<AgentExecution?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Execuções em <see cref="ExecutionStatus.Running"/> sem sinal de vida desde
    /// <paramref name="staleSince"/>. São as candidatas a retomada: foram
    /// interrompidas sem conseguir registrar a própria falha.
    /// </summary>
    Task<IReadOnlyList<AgentExecution>> ListResumableAsync(
        DateTimeOffset staleSince, CancellationToken cancellationToken = default);

    /// <summary>
    /// True se o cancelamento desta execução foi pedido.
    ///
    /// Consulta que IGNORA o rastreador de mudanças de propósito. Carregar a
    /// entidade devolveria a instância já rastreada por esta unidade de trabalho,
    /// que não enxerga um cancelamento gravado por outra — e o motor nunca
    /// perceberia o pedido. É por isso que existe um método próprio em vez de
    /// reler a entidade.
    /// </summary>
    Task<bool> IsCancellationRequestedAsync(
        Guid executionId, CancellationToken cancellationToken = default);

    void Add(AgentExecution execution);
}

/// <summary>
/// Validação de caminho declarado pelo modelo.
///
/// Existe como porta separada porque a análise do agente cita arquivos, e cada
/// citação precisa ser verificada contra o disco — passando pelo mesmo path jail
/// das ferramentas, nunca por uma combinação de caminho feita à mão.
/// </summary>
public interface IWorkspaceFileValidator
{
    /// <summary>
    /// True se o caminho relativo resolve, dentro do workspace, para um arquivo
    /// que existe.
    /// </summary>
    /// <param name="failureReason">
    /// Motivo da recusa quando o resultado é falso: fora do workspace, link,
    /// inexistente. A mensagem entra no relatório de validação da análise.
    /// </param>
    bool FileExists(string workspaceRootPath, string relativePath, out string? failureReason);
}

/// <summary>Desfecho de uma execução conduzida pelo motor.</summary>
public sealed record AgentExecutionOutcome
{
    public required ExecutionStatus Status { get; init; }

    /// <summary>Análise produzida, quando houve.</summary>
    public Guid? AnalysisId { get; init; }

    public required int Iterations { get; init; }

    public required int ToolCalls { get; init; }

    public required decimal TotalCost { get; init; }

    public string? Message { get; init; }

    /// <summary>Situação em que a demanda ficou.</summary>
    public Domain.Demands.DemandStatus? DemandStatus { get; init; }
}

/// <summary>
/// Motor de execução de um agente sobre uma demanda.
///
/// A implementação vive em <c>VoxAgents.AgentEngine</c>, que não conhece a API
/// nem o ORM. Esta porta existe para que o Worker e a API possam acioná-lo sem
/// referenciar o motor diretamente.
/// </summary>
public interface IAgentExecutionEngine
{
    /// <summary>
    /// Conduz a execução até um desfecho. Retoma do último checkpoint quando a
    /// execução já tinha começado.
    /// </summary>
    Task<AgentExecutionOutcome> RunAsync(
        Guid executionId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Fila de demandas prontas para análise.
///
/// A aquisição e a transição para <c>Analyzing</c> são uma única operação de
/// propósito: separá-las abriria uma janela em que dois workers pegam a mesma
/// demanda.
/// </summary>
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification =
        "CA1711 reserva o sufixo 'Queue' para tipos derivados de System.Collections.Queue. " +
        "Aqui 'fila' é o conceito do domínio — a fila de demandas da especificação (ADR-010) — " +
        "e renomeá-la afastaria o código do vocabulário do produto. Mesmo caso de AgentPermission.")]
public interface IDemandQueue
{
    /// <summary>
    /// Toma a próxima demanda da fila e a move para <c>Analyzing</c>.
    /// Devolve null quando não há nada a fazer, ou quando outro worker ganhou a
    /// corrida — o que não é erro.
    /// </summary>
    Task<Guid?> TryClaimNextAsync(string workerId, CancellationToken cancellationToken = default);

    /// <summary>Demandas aguardando análise. Para log e diagnóstico.</summary>
    Task<int> CountWaitingAsync(CancellationToken cancellationToken = default);
}
