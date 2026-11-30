using Microsoft.EntityFrameworkCore;
using VoxAgents.Application.Abstractions;
using VoxAgents.Infrastructure.Persistence;

namespace VoxAgents.Infrastructure.Diagnostics;

/// <summary>
/// Consultas de diagnostico do banco. Usadas por health checks e pelo endpoint
/// de diagnostico, nunca por casos de uso de negocio.
/// </summary>
internal sealed class VoxAgentsDbConnectivity(VoxAgentsDbContext dbContext) : IVoxAgentsDbConnectivity
{
    public async Task<string?> GetServerVersionAsync(CancellationToken cancellationToken = default)
    {
        var connection = dbContext.Database.GetDbConnection();

        if (connection.State != System.Data.ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        return connection.ServerVersion;
    }

    public async Task<bool> IsPgVectorInstalledAsync(CancellationToken cancellationToken = default)
    {
        // Consulta parametrizada em catalogo do sistema; sem concatenacao de SQL.
        var found = await dbContext.Database
            .SqlQuery<string>($"SELECT extname AS \"Value\" FROM pg_extension WHERE extname = 'vector'")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return found.Count > 0;
    }

    public async Task<MigrationStatus> GetMigrationStatusAsync(CancellationToken cancellationToken = default)
    {
        var applied = await dbContext.Database
            .GetAppliedMigrationsAsync(cancellationToken)
            .ConfigureAwait(false);

        var pending = await dbContext.Database
            .GetPendingMigrationsAsync(cancellationToken)
            .ConfigureAwait(false);

        return new MigrationStatus(applied.Count(), [.. pending]);
    }
}
