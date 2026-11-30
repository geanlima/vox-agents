using VoxAgents.Application.Abstractions;

namespace VoxAgents.Api.Diagnostics;

/// <summary>
/// Diagnostico de infraestrutura, usado na validacao das fases e na operacao.
/// Nao expoe connection string, usuario, host nem qualquer credencial.
/// </summary>
internal static class DiagnosticsEndpoints
{
    internal static IEndpointRouteBuilder MapDiagnosticsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/diagnostics").WithTags("Diagnostics");

        group.MapGet("/database", async (
            IVoxAgentsDbConnectivity connectivity,
            CancellationToken cancellationToken) =>
        {
            var version = await connectivity.GetServerVersionAsync(cancellationToken).ConfigureAwait(false);
            var pgVector = await connectivity.IsPgVectorInstalledAsync(cancellationToken).ConfigureAwait(false);
            var migrations = await connectivity.GetMigrationStatusAsync(cancellationToken).ConfigureAwait(false);

            return Results.Ok(new DatabaseDiagnosticsResponse(
                ServerVersion: version,
                PgVectorInstalled: pgVector,
                AppliedMigrations: migrations.AppliedCount,
                PendingMigrations: migrations.PendingMigrations,
                SchemaUpToDate: migrations.IsUpToDate));
        })
        .WithName("GetDatabaseDiagnostics")
        .WithSummary("Versao do PostgreSQL, presenca do pgvector e estado das migrations.");

        return app;
    }
}

/// <summary>Resposta do diagnostico de banco de dados.</summary>
internal sealed record DatabaseDiagnosticsResponse(
    string? ServerVersion,
    bool PgVectorInstalled,
    int AppliedMigrations,
    IReadOnlyList<string> PendingMigrations,
    bool SchemaUpToDate);
