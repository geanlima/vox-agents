using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VoxAgents.Application.Abstractions;
using VoxAgents.Application.Ai;
using VoxAgents.Application.Demands;
using VoxAgents.Application.Tools;
using VoxAgents.Infrastructure.Ai;
using VoxAgents.AgentEngine;
using VoxAgents.Infrastructure.Agents;
using VoxAgents.Infrastructure.Tools;
using VoxAgents.Tools.FileSystem;
using VoxAgents.Tools.PowerBuilder;
using VoxAgents.Infrastructure.Auditing;
using VoxAgents.Infrastructure.Diagnostics;
using VoxAgents.Infrastructure.FileSystem;
using VoxAgents.Infrastructure.Persistence;

namespace VoxAgents.Infrastructure;

/// <summary>Ponto unico de registro da camada de infraestrutura.</summary>
public static class DependencyInjection
{
    /// <summary>Nome da connection string esperada na configuracao.</summary>
    public const string ConnectionStringName = "VoxAgentsDb";

    /// <summary>Nome do health check de banco de dados.</summary>
    public const string DatabaseHealthCheckName = "postgresql";

    /// <summary>
    /// Registra persistencia, auditoria e diagnostico.
    /// A connection string vem de user-secrets em desenvolvimento e de variavel de
    /// ambiente em producao (ADR-008). Nunca de appsettings.json versionado.
    /// </summary>
    public static IServiceCollection AddVoxAgentsInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString(ConnectionStringName);

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"""
                Connection string '{ConnectionStringName}' nao configurada.

                Desenvolvimento:
                  dotnet user-secrets set "ConnectionStrings:{ConnectionStringName}" "<valor>" --project src/VoxAgents.Api

                Producao:
                  variavel de ambiente ConnectionStrings__{ConnectionStringName}

                Nunca gravar a connection string em appsettings.json versionado.
                """);
        }

        services.AddDbContext<VoxAgentsDbContext>(options =>
        {
            options.UseNpgsql(connectionString, npgsql =>
            {
                npgsql.MigrationsAssembly(typeof(VoxAgentsDbContext).Assembly.FullName);
                npgsql.MigrationsHistoryTable("__ef_migrations_history");
                npgsql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(5), errorCodesToAdd: null);
                npgsql.CommandTimeout(30);
            });

            // snake_case: o banco sera consultado por pessoas em psql, nao so pelo ORM.
            options.UseSnakeCaseNamingConvention();
        });

        services.AddScoped<IAuditTrail, AuditTrail>();
        services.AddScoped<IVoxAgentsDbConnectivity, VoxAgentsDbConnectivity>();

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IAgentRepository, AgentRepository>();
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IDemandRepository, DemandRepository>();
        services.AddScoped<IAgentExecutionRepository, AgentExecutionRepository>();
        services.AddScoped<IDemandAnalysisQuery, DemandAnalysisQuery>();
        services.AddScoped<IDemandQueue, DemandQueue>();

        // O validador usa o mesmo path jail das ferramentas: uma segunda forma de
        // combinar caminho seria uma segunda chance de errar.
        services.AddSingleton<IWorkspaceFileValidator, WorkspaceFileValidator>();

        services.AddSingleton<IDirectoryProbe, PhysicalDirectoryProbe>();

        AddAiProviders(services, configuration);
        AddAgentTools(services);
        AddAgentDefinitions(services, configuration);

        services.AddHealthChecks()
            .AddDbContextCheck<VoxAgentsDbContext>(
                name: DatabaseHealthCheckName,
                tags: ["ready", "db"]);

        return services;
    }

    /// <summary>
    /// Registra o carregador de definições de agente.
    ///
    /// O caminho é configurável por `VoxAgents:AgentDefinitionsPath`. Sem
    /// configuração, a pasta `agents` é procurada subindo a partir do diretório da
    /// aplicação — o que funciona igual rodando por `dotnet run` e sob o host de
    /// teste, sem cada um precisar saber a profundidade do outro.
    /// </summary>
    private static void AddAgentDefinitions(IServiceCollection services, IConfiguration configuration)
    {
        var configured = configuration["VoxAgents:AgentDefinitionsPath"];

        var path = string.IsNullOrWhiteSpace(configured)
            ? FindAgentsFolder() ?? Path.Combine(AppContext.BaseDirectory, "agents")
            : Path.GetFullPath(configured);

        services.AddSingleton(new AgentDefinitionLoader(path));
    }

    private static string? FindAgentsFolder()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        // Oito níveis cobrem bin/<config>/<tfm> em src/ e em tests/ com folga.
        for (var i = 0; i < 8 && current is not null; i++)
        {
            var candidate = Path.Combine(current.FullName, "agents");

            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return null;
    }

    /// <summary>
    /// Registra as ferramentas dos agentes.
    ///
    /// Na Sprint 01, TODAS são de leitura (ADR-014). A garantia é por ausência de
    /// capacidade, não por instrução ao modelo: não existe aqui nenhuma ferramenta
    /// que escreva, e um teste falha se alguma aparecer.
    /// </summary>
    private static void AddAgentTools(IServiceCollection services)
    {
        services.AddSingleton<IAgentTool, ListDirectoryTool>();
        services.AddSingleton<IAgentTool, FindFilesTool>();
        services.AddSingleton<IAgentTool, ReadFileTool>();
        services.AddSingleton<IAgentTool, SearchContentTool>();

        services.AddSingleton<IAgentTool, ListPowerBuilderObjectsTool>();
        services.AddSingleton<IAgentTool, AnalyzePowerBuilderObjectTool>();

        services.AddSingleton<IToolRegistry, ToolRegistry>();

        services.AddScoped<IToolExecutionJournal, ToolExecutionJournal>();
        services.AddScoped<IAgentToolInvoker, AgentToolInvoker>();

        // O motor vive em VoxAgents.AgentEngine e é acionado pela porta: nem o
        // Worker nem a API referenciam o motor diretamente.
        services.AddScoped<IAgentExecutionEngine, AgentExecutionEngine>();
    }

    /// <summary>
    /// Registra os provedores de inteligência artificial.
    ///
    /// A ausência de credencial <b>não</b> impede a aplicação de subir: o provedor
    /// é registrado como não configurado, o registro informa isso e a falha
    /// acontece na primeira tentativa de uso, com mensagem dizendo qual comando
    /// executar. Derrubar a aplicação por falta de chave impediria até consultar
    /// uma demanda já analisada.
    /// </summary>
    private static void AddAiProviders(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AnthropicOptions>()
            .Bind(configuration.GetSection(AnthropicOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<AnthropicOptions>, AnthropicOptionsValidator>();

        // Anthropic Claude é o provedor primário (ADR-018). OpenAI, Azure OpenAI,
        // Gemini e modelos locais entram como adaptadores próprios quando houver
        // agente que os use: registrar adaptador que ninguém chama é código que
        // não é exercitado por nenhum teste.
        services.AddSingleton<IAiProvider, AnthropicAiProvider>();
        services.AddSingleton<IAiProviderRegistry, AiProviderRegistry>();

        services.AddSingleton<IModelPricing, ModelPricingTable>();

        services.AddScoped<AiUsageRepository>();
        services.AddScoped<IAiUsageReader>(sp => sp.GetRequiredService<AiUsageRepository>());
        services.AddScoped<IAiUsageWriter>(sp => sp.GetRequiredService<AiUsageRepository>());
        services.AddScoped<IAiBudgetGate, AiBudgetGate>();
    }
}
