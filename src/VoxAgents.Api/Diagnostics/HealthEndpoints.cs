using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace VoxAgents.Api.Diagnostics;

/// <summary>
/// Health checks da plataforma.
///
/// Liveness e readiness sao separados de proposito: um processo vivo mas sem banco
/// nao deve receber trafego, e tambem nao deve ser reiniciado em loop por isso.
/// </summary>
internal static class HealthEndpoints
{
    internal static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        // Estado completo, com o resultado de cada verificacao.
        app.MapHealthChecks("/health", new HealthCheckOptions
        {
            ResponseWriter = WriteDetailedResponse
        });

        // Liveness: o processo responde. Nenhuma dependencia externa e consultada.
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false
        });

        // Readiness: apto a receber trafego, incluindo o banco de dados.
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains("ready"),
            ResponseWriter = WriteDetailedResponse
        });

        return app;
    }

    private static async Task WriteDetailedResponse(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";

        var payload = new
        {
            status = report.Status.ToString(),
            totalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 1),
            checks = report.Entries.Select(entry => new
            {
                name = entry.Key,
                status = entry.Value.Status.ToString(),
                durationMs = Math.Round(entry.Value.Duration.TotalMilliseconds, 1),
                // A mensagem de excecao nao e exposta: pode conter host, usuario ou
                // detalhe de conexao. O log estruturado guarda o diagnostico completo.
                description = entry.Value.Status == HealthStatus.Healthy
                    ? entry.Value.Description
                    : "Verificacao falhou. Consulte os logs da aplicacao."
            })
        };

        await context.Response
            .WriteAsync(JsonSerializer.Serialize(payload, SerializerOptions))
            .ConfigureAwait(false);
    }

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };
}
