namespace VoxAgents.IntegrationTests;

/// <summary>
/// Acesso a connection string do banco de teste.
///
/// Se a variavel de ambiente nao estiver definida, os testes sao marcados como
/// IGNORADOS, nunca como aprovados. Teste que nao executou nao e teste que passou
/// (ver docs/SECURITY.md e o criterio de independencia da Helena).
/// </summary>
internal static class TestDatabase
{
    internal const string EnvironmentVariableName = "VOXAGENTS_TEST_CONNECTION";

    internal static string? ConnectionString =>
        Environment.GetEnvironmentVariable(EnvironmentVariableName);

    /// <summary>
    /// Devolve a connection string ou interrompe o teste como ignorado,
    /// informando exatamente o que falta configurar.
    /// </summary>
    internal static string RequireConnectionString()
    {
        var connectionString = ConnectionString;

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Assert.Skip(
                $"""
                {EnvironmentVariableName} nao definida: nenhum banco de teste disponivel.

                Para executar:
                  docker compose up -d
                  $env:{EnvironmentVariableName} = "Host=localhost;Port=5433;Database=voxagents;Username=voxagents;Password=<senha do .env>"
                """);
        }

        return connectionString!;
    }
}
