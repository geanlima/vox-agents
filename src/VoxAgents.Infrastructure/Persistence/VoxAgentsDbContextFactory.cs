using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace VoxAgents.Infrastructure.Persistence;

/// <summary>
/// Fabrica de design-time usada apenas pelas ferramentas do EF Core
/// (dotnet ef migrations / database update).
///
/// Le a connection string da variavel de ambiente VOXAGENTS_DESIGN_CONNECTION
/// para nao exigir que a aplicacao suba nem que a credencial fique em arquivo.
/// </summary>
internal sealed class VoxAgentsDbContextFactory : IDesignTimeDbContextFactory<VoxAgentsDbContext>
{
    private const string EnvironmentVariableName = "VOXAGENTS_DESIGN_CONNECTION";

    public VoxAgentsDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable(EnvironmentVariableName);

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // Para 'migrations add' o EF nao precisa conectar; um valor sintetico basta
            // e evita exigir banco disponivel apenas para gerar o arquivo de migration.
            connectionString = "Host=localhost;Port=5433;Database=voxagents;Username=voxagents;Password=design-time-placeholder";
        }

        var options = new DbContextOptionsBuilder<VoxAgentsDbContext>()
            .UseNpgsql(connectionString, npgsql =>
            {
                npgsql.MigrationsAssembly(typeof(VoxAgentsDbContext).Assembly.FullName);
                npgsql.MigrationsHistoryTable("__ef_migrations_history");
            })
            .UseSnakeCaseNamingConvention()
            .Options;

        return new VoxAgentsDbContext(options);
    }
}
