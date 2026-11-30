using Microsoft.EntityFrameworkCore;
using VoxAgents.Domain.Auditing;
using VoxAgents.Infrastructure.Persistence;

namespace VoxAgents.IntegrationTests.Infrastructure;

/// <summary>
/// Verifica contra o PostgreSQL real que a fundacao da Fase B esta de pe:
/// versao do servidor, extensao pgvector, migration aplicada e imutabilidade
/// da trilha de auditoria.
/// </summary>
public sealed class DatabaseSchemaTests
{
    private static VoxAgentsDbContext CreateContext(string connectionString)
    {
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

    [Fact]
    public async Task Banco_ERespondeNaVersao18()
    {
        await using var context = CreateContext(TestDatabase.RequireConnectionString());

        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        var version = context.Database.GetDbConnection().ServerVersion;

        version.ShouldNotBeNullOrWhiteSpace();
        version.ShouldStartWith("18.", Case.Sensitive,
            "A plataforma foi desenhada para PostgreSQL 18 (ADR-003).");
    }

    [Fact]
    public async Task Banco_TemExtensaoPgVectorInstalada()
    {
        await using var context = CreateContext(TestDatabase.RequireConnectionString());

        var extensoes = await context.Database
            .SqlQuery<string>($"SELECT extname AS \"Value\" FROM pg_extension")
            .ToListAsync(TestContext.Current.CancellationToken);

        extensoes.ShouldContain("vector",
            "pgvector precisa existir antes da memoria vetorial da Sprint 03.");
    }

    [Fact]
    public async Task Banco_NaoTemMigrationsPendentes()
    {
        await using var context = CreateContext(TestDatabase.RequireConnectionString());

        var aplicadas = await context.Database.GetAppliedMigrationsAsync(TestContext.Current.CancellationToken);
        var pendentes = await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken);

        aplicadas.ShouldNotBeEmpty("A migration inicial deve estar aplicada.");
        pendentes.ShouldBeEmpty(
            $"Migrations pendentes: {string.Join(", ", pendentes)}. Execute 'dotnet ef database update'.");
    }

    [Fact]
    public async Task AuditLog_GravaELeDeVolta()
    {
        await using var context = CreateContext(TestDatabase.RequireConnectionString());
        var correlationId = $"test-{Guid.NewGuid():N}";

        var entry = AuditLog.Create(
            DateTimeOffset.UtcNow,
            AuditCategory.System,
            "IntegrationTestWrite",
            AuditOutcome.Succeeded,
            correlationId: correlationId);

        context.AuditLogs.Add(entry);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var lido = await context.AuditLogs
            .AsNoTracking()
            .SingleAsync(x => x.CorrelationId == correlationId, TestContext.Current.CancellationToken);

        lido.Action.ShouldBe("IntegrationTestWrite");
        lido.Category.ShouldBe(AuditCategory.System);
        lido.Outcome.ShouldBe(AuditOutcome.Succeeded);
        lido.OccurredAt.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public async Task AuditLog_RecusaAlteracao()
    {
        await using var context = CreateContext(TestDatabase.RequireConnectionString());
        var correlationId = $"test-{Guid.NewGuid():N}";

        context.AuditLogs.Add(AuditLog.Create(
            DateTimeOffset.UtcNow, AuditCategory.Security, "ImmutabilityProbe",
            AuditOutcome.Succeeded, correlationId: correlationId));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var registro = await context.AuditLogs
            .SingleAsync(x => x.CorrelationId == correlationId, TestContext.Current.CancellationToken);

        // Alteracao por reflexao: simula exatamente o que um bug ou um agente
        // mal-intencionado tentaria fazer para reescrever a trilha.
        typeof(AuditLog).GetProperty(nameof(AuditLog.Detail))!
            .SetValue(registro, "tentativa de reescrita");
        context.Entry(registro).Property(x => x.Detail).IsModified = true;

        var ex = await Should.ThrowAsync<InvalidOperationException>(
            () => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        ex.Message.ShouldContain("append-only");
    }

    [Fact]
    public async Task AuditLog_RecusaRemocao()
    {
        await using var context = CreateContext(TestDatabase.RequireConnectionString());
        var correlationId = $"test-{Guid.NewGuid():N}";

        context.AuditLogs.Add(AuditLog.Create(
            DateTimeOffset.UtcNow, AuditCategory.Security, "DeletionProbe",
            AuditOutcome.Succeeded, correlationId: correlationId));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var registro = await context.AuditLogs
            .SingleAsync(x => x.CorrelationId == correlationId, TestContext.Current.CancellationToken);

        context.AuditLogs.Remove(registro);

        var ex = await Should.ThrowAsync<InvalidOperationException>(
            () => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        ex.Message.ShouldContain("append-only");
    }
}
