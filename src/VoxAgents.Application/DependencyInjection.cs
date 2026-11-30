using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using VoxAgents.Application.Agents;
using VoxAgents.Application.Ai;
using VoxAgents.Application.Demands;
using VoxAgents.Application.Projects;

namespace VoxAgents.Application;

/// <summary>Ponto único de registro da camada de aplicação.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registra casos de uso e validadores.
    ///
    /// Os validadores são internos ao assembly e registrados por varredura: um
    /// contrato novo com validador novo passa a valer sem tocar neste arquivo, e
    /// sem ficar sem validação por esquecimento.
    /// </summary>
    public static IServiceCollection AddVoxAgentsApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddValidatorsFromAssemblyContaining<CreateAgentRequestValidator>(
            includeInternalTypes: true);

        services.AddScoped<AgentService>();
        services.AddScoped<ProjectService>();
        services.AddScoped<DemandService>();
        services.AddScoped<AiCompletionService>();
        services.AddScoped<DemandAnalysisService>();

        // TimeProvider.System em vez de DateTimeOffset.UtcNow espalhado: permite
        // que os testes controlem o tempo sem abstração própria de relógio.
        services.TryAddSingletonTimeProvider();

        return services;
    }

    private static void TryAddSingletonTimeProvider(this IServiceCollection services)
    {
        if (services.All(d => d.ServiceType != typeof(TimeProvider)))
        {
            services.AddSingleton(TimeProvider.System);
        }
    }
}
