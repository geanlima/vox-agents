using Microsoft.EntityFrameworkCore;
using VoxAgents.Application.Abstractions;
using VoxAgents.Domain.Executions;
using VoxAgents.Tools.FileSystem;

namespace VoxAgents.Infrastructure.Persistence;

internal sealed class AgentExecutionRepository(VoxAgentsDbContext dbContext)
    : IAgentExecutionRepository
{
    /// <summary>
    /// Carrega a execução com os passos.
    ///
    /// Os passos são necessários porque <c>AddStep</c> incrementa
    /// <c>IterationCount</c>, e o teto de iterações é verificado contra ele: sem
    /// a coleção carregada, uma execução retomada recomeçaria a contagem do zero
    /// e o teto deixaria de valer.
    /// </summary>
    public Task<AgentExecution?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.AgentExecutions
            .Include(e => e.Steps)
            .FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

    public async Task<IReadOnlyList<AgentExecution>> ListResumableAsync(
        DateTimeOffset staleSince, CancellationToken cancellationToken = default) =>
        await dbContext.AgentExecutions
            .Where(e => e.Status == ExecutionStatus.Running
                        && (e.LastHeartbeatAt == null || e.LastHeartbeatAt < staleSince))
            .OrderBy(e => e.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    /// <summary>
    /// Projeção de uma coluna, sem rastreamento: é o que garante que o valor vem
    /// do banco e não do cache desta unidade de trabalho.
    /// </summary>
    public async Task<bool> IsCancellationRequestedAsync(
        Guid executionId, CancellationToken cancellationToken = default) =>
        await dbContext.AgentExecutions
            .AsNoTracking()
            .Where(e => e.Id == executionId)
            .Select(e => e.CancellationRequestedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false) is not null;

    public void Add(AgentExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        dbContext.AgentExecutions.Add(execution);
    }
}

/// <summary>
/// Verifica se um caminho citado pelo modelo existe de fato.
///
/// Delega a resolução ao <see cref="WorkspacePathJail"/>, o mesmo das ferramentas:
/// uma segunda forma de combinar caminho seria uma segunda chance de errar, e
/// errar aqui significa aceitar como verdadeiro um arquivo de fora da árvore.
/// </summary>
internal sealed class WorkspaceFileValidator : IWorkspaceFileValidator
{
    public bool FileExists(string workspaceRootPath, string relativePath, out string? failureReason)
    {
        failureReason = null;

        if (string.IsNullOrWhiteSpace(relativePath))
        {
            failureReason = "o caminho está vazio.";
            return false;
        }

        try
        {
            var resolved = WorkspacePathJail.Resolve(workspaceRootPath, relativePath);

            if (File.Exists(resolved.FullPath))
            {
                return true;
            }

            failureReason = "o arquivo não existe no workspace.";
            return false;
        }
        catch (PathJailViolationException ex)
        {
            failureReason = ex.Reason;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failureReason = $"o caminho não pôde ser verificado ({ex.GetType().Name}).";
            return false;
        }
    }
}
