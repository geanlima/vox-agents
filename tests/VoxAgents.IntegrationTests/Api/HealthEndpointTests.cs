using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace VoxAgents.IntegrationTests.Api;

/// <summary>
/// Verifica os criterios de aceite da Fase B que dependem da API em execucao:
/// health check respondendo e diagnostico de banco coerente com o container.
/// </summary>
public sealed class HealthEndpointTests
{
    [Fact]
    public async Task Liveness_RespondeSemConsultarDependencias()
    {
        await using var factory = new VoxAgentsApiFactory(TestDatabase.RequireConnectionString());
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Readiness_RelataBancoSaudavel()
    {
        await using var factory = new VoxAgentsApiFactory(TestDatabase.RequireConnectionString());
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(body);

        document.RootElement.GetProperty("status").GetString().ShouldBe("Healthy");

        var checks = document.RootElement.GetProperty("checks").EnumerateArray().ToList();
        checks.ShouldNotBeEmpty("Readiness sem nenhuma verificacao nao prova nada.");
        checks.ShouldContain(c => c.GetProperty("name").GetString() == "postgresql");
    }

    [Fact]
    public async Task Readiness_NaoVazaDetalheDeConexaoNaResposta()
    {
        await using var factory = new VoxAgentsApiFactory(TestDatabase.RequireConnectionString());
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        body.ShouldNotContain("Password", Case.Insensitive);
        body.ShouldNotContain("Username", Case.Insensitive);
        body.ShouldNotContain("Host=", Case.Insensitive);
    }

    [Fact]
    public async Task Diagnostico_ConfirmaPostgres18ComPgVectorESemMigrationPendente()
    {
        await using var factory = new VoxAgentsApiFactory(TestDatabase.RequireConnectionString());
        using var client = factory.CreateClient();

        var payload = await client.GetFromJsonAsync<DatabaseDiagnostics>(
            new Uri("/api/diagnostics/database", UriKind.Relative),
            TestContext.Current.CancellationToken);

        payload.ShouldNotBeNull();
        payload.ServerVersion.ShouldStartWith("18.");
        payload.PgVectorInstalled.ShouldBeTrue();
        payload.AppliedMigrations.ShouldBeGreaterThan(0);
        payload.PendingMigrations.ShouldBeEmpty();
        payload.SchemaUpToDate.ShouldBeTrue();
    }

    private sealed record DatabaseDiagnostics(
        string? ServerVersion,
        bool PgVectorInstalled,
        int AppliedMigrations,
        IReadOnlyList<string> PendingMigrations,
        bool SchemaUpToDate);
}
