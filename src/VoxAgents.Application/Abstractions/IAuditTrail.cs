using VoxAgents.Domain.Auditing;

namespace VoxAgents.Application.Abstractions;

/// <summary>
/// Porta de escrita da trilha de auditoria. A implementacao vive em Infrastructure.
///
/// Deliberadamente nao expoe leitura nem remocao: nenhum caso de uso, e muito menos
/// um agente, deve poder apagar ou reescrever auditoria (ver docs/SECURITY.md).
/// </summary>
public interface IAuditTrail
{
    /// <summary>Enfileira um registro de auditoria na unidade de trabalho corrente.</summary>
    Task RecordAsync(AuditLog entry, CancellationToken cancellationToken = default);
}
