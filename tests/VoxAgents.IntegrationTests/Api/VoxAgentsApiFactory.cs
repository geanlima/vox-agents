using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using VoxAgents.Infrastructure;

namespace VoxAgents.IntegrationTests.Api;

/// <summary>
/// Host de teste da API. A connection string é injetada por configuração, nunca
/// lida de arquivo versionado nem embutida no código de teste.
/// </summary>
/// <param name="connectionString">Banco de teste.</param>
/// <param name="configureServices">
/// Substituições de serviço. É assim que o provedor de IA real é trocado por um
/// dublê: o motor de agentes precisa ser exercitado de ponta a ponta contra o
/// banco de verdade, mas sem rede e sem custo.
/// </param>
internal sealed class VoxAgentsApiFactory(
    string connectionString,
    Action<IServiceCollection>? configureServices = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseSetting(
            $"ConnectionStrings:{DependencyInjection.ConnectionStringName}",
            connectionString);

        builder.UseEnvironment("Development");

        if (configureServices is not null)
        {
            builder.ConfigureServices(configureServices);
        }
    }
}
