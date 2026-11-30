using Serilog;
using VoxAgents.Application;
using VoxAgents.Infrastructure;
using VoxAgents.Worker;

// Logger de bootstrap local. Pelo mesmo motivo da API: o Log.Logger estático do
// Serilog é global, congela na primeira configuração e impediria hospedar o
// Worker mais de uma vez no mesmo processo. O logger da aplicação vive na
// injeção de dependência.
using var bootstrapLogger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateLogger();

try
{
    var builder = Host.CreateApplicationBuilder(args);

    // O Worker usa a mesma configuração e os mesmos segredos da API. A chamada é
    // explícita para não depender de o ambiente ser Development: sem isso, o
    // Worker subiria sem connection string fora do ambiente de desenvolvimento.
    builder.Configuration.AddUserSecrets<ExecutionHostService>(optional: true);

    builder.Services.AddSerilog((services, configuration) => configuration
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .WriteTo.Console());

    builder.Services.AddVoxAgentsApplication();
    builder.Services.AddVoxAgentsInfrastructure(builder.Configuration);

    builder.Services.AddHostedService<ExecutionHostService>();

    var host = builder.Build();
    await host.RunAsync().ConfigureAwait(false);
    return 0;
}
catch (Exception ex)
{
    bootstrapLogger.Fatal(ex, "O Worker do VoxAgents encerrou de forma inesperada durante a inicialização.");
    return 1;
}
