namespace VoxAgents.Application.Abstractions;

/// <summary>
/// Verificacao de conectividade com o banco, usada pelos health checks e pelo
/// diagnostico de inicializacao. Mantida fora do EF Core para que a camada de
/// aplicacao nao dependa do ORM.
/// </summary>
public interface IVoxAgentsDbConnectivity
{
    /// <summary>Versao do servidor PostgreSQL, ou null se indisponivel.</summary>
    Task<string?> GetServerVersionAsync(CancellationToken cancellationToken = default);

    /// <summary>True se a extensao pgvector estiver instalada no banco corrente.</summary>
    Task<bool> IsPgVectorInstalledAsync(CancellationToken cancellationToken = default);

    /// <summary>Migrations registradas no banco que o codigo atual nao conhece, e vice-versa.</summary>
    Task<MigrationStatus> GetMigrationStatusAsync(CancellationToken cancellationToken = default);
}

/// <summary>Estado das migrations no banco em relacao ao assembly carregado.</summary>
/// <param name="AppliedCount">Quantidade de migrations ja aplicadas.</param>
/// <param name="PendingMigrations">Migrations conhecidas pelo codigo e ainda nao aplicadas.</param>
public sealed record MigrationStatus(int AppliedCount, IReadOnlyList<string> PendingMigrations)
{
    public bool IsUpToDate => PendingMigrations.Count == 0;
}
