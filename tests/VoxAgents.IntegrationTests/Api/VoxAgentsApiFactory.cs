using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using VoxAgents.Infrastructure;

namespace VoxAgents.IntegrationTests.Api;

/// <summary>
/// Host de teste da API. A connection string e injetada por configuracao, nunca
/// lida de arquivo versionado nem embutida no codigo de teste.
/// </summary>
internal sealed class VoxAgentsApiFactory(string connectionString)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseSetting(
            $"ConnectionStrings:{DependencyInjection.ConnectionStringName}",
            connectionString);

        builder.UseEnvironment("Development");
    }
}
