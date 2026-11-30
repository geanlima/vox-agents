using VoxAgents.Application.Ai;
using VoxAgents.Domain.Agents;

namespace VoxAgents.Api.Diagnostics;

/// <summary>
/// Diagnóstico dos provedores de inteligência artificial.
///
/// Diz quais provedores a plataforma conhece e quais estão realmente
/// configurados — sem jamais revelar qualquer parte de uma credencial. É assim
/// que se verifica o impedimento I-09 sem abrir o arquivo de segredos.
/// </summary>
internal static class AiDiagnosticsEndpoints
{
    internal static IEndpointRouteBuilder MapAiDiagnosticsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/diagnostics").WithTags("Diagnostics");

        group.MapGet("/ai", (IAiProviderRegistry registry, IModelPricing pricing) =>
            {
                var providers = registry.RegisteredKinds
                    .Select(kind => new AiProviderStatus(
                        Provider: kind,
                        IsConfigured: registry.TryResolve(kind, out _)))
                    .OrderBy(p => p.Provider.ToString(), StringComparer.Ordinal)
                    .ToArray();

                return Results.Ok(new AiDiagnosticsResponse(
                    PricingVersion: pricing.Version,
                    Currency: pricing.Currency,
                    Providers: providers));
            })
            .WithName("GetAiDiagnostics")
            .WithSummary("Provedores de IA registrados e versão da tabela de preços.")
            .WithDescription(
                "Informa apenas se cada provedor está configurado. Nenhum valor de credencial, " +
                "nem fragmento dele, aparece na resposta.")
            .Produces<AiDiagnosticsResponse>();

        return app;
    }
}

internal sealed record AiProviderStatus(AiProviderKind Provider, bool IsConfigured);

internal sealed record AiDiagnosticsResponse(
    string PricingVersion,
    string Currency,
    IReadOnlyList<AiProviderStatus> Providers);
