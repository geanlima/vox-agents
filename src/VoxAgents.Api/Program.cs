using System.Text.Json.Serialization;
using Serilog;
using VoxAgents.Api.Diagnostics;
using VoxAgents.Api.Endpoints;
using VoxAgents.Api.Infrastructure;
using VoxAgents.Application;
using VoxAgents.Infrastructure;

// Logger de bootstrap local, para registrar falhas anteriores à construção do host.
//
// Deliberadamente NÃO usa o Log.Logger estático do Serilog: aquele é global, só
// pode ser configurado uma vez por processo e congela na primeira configuração.
// Usá-lo torna a API hospedável apenas uma vez, o que quebra qualquer cenário em
// que vários hosts subam no mesmo processo — testes de integração, entre outros.
// O logger da aplicação vive no contêiner de injeção de dependência.
using var bootstrapLogger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Services.AddSerilog((services, configuration) => configuration
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .WriteTo.Console());

    builder.Services.AddVoxAgentsApplication();
    builder.Services.AddVoxAgentsInfrastructure(builder.Configuration);

    // Enums trafegam como texto, na entrada e na saída. Um enum numérico em API
    // pública é opaco para quem integra e muda de significado se os membros do
    // enum forem reordenados — o mesmo motivo pelo qual são persistidos como texto.
    builder.Services.ConfigureHttpJsonOptions(options =>
    {
        options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

    builder.Services.AddOpenApi();
    builder.Services.AddProblemDetails();
    builder.Services.AddExceptionHandler<VoxAgentsExceptionHandler>();

    var app = builder.Build();

    app.UseSerilogRequestLogging();
    app.UseExceptionHandler();
    app.UseStatusCodePages();

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
    }

    app.MapHealthEndpoints();
    app.MapDiagnosticsEndpoints();
    app.MapAiDiagnosticsEndpoints();

    app.MapAgentEndpoints();
    app.MapProjectEndpoints();
    app.MapDemandEndpoints();
    app.MapAgentDefinitionEndpoint();
    app.MapAnalysisEndpoints();

    await app.RunAsync().ConfigureAwait(false);
    return 0;
}
catch (Exception ex)
{
    bootstrapLogger.Fatal(ex, "A API do VoxAgents encerrou de forma inesperada durante a inicialização.");
    return 1;
}
