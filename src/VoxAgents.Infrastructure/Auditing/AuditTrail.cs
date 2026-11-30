using VoxAgents.Application.Abstractions;
using VoxAgents.Domain.Auditing;
using VoxAgents.Infrastructure.Persistence;

namespace VoxAgents.Infrastructure.Auditing;

/// <summary>
/// Grava auditoria na unidade de trabalho corrente. A persistencia efetiva ocorre
/// no SaveChanges do caso de uso, para que o registro de auditoria participe da
/// mesma transacao do fato auditado.
/// </summary>
internal sealed class AuditTrail(VoxAgentsDbContext dbContext) : IAuditTrail
{
    public Task RecordAsync(AuditLog entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        dbContext.AuditLogs.Add(entry);
        return Task.CompletedTask;
    }
}
