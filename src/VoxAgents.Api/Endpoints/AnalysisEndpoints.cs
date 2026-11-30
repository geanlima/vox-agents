using VoxAgents.Api.Infrastructure;
using VoxAgents.Application.Agents;
using VoxAgents.Application.Demands;
using VoxAgents.Infrastructure.Agents;

namespace VoxAgents.Api.Endpoints;

/// <summary>Cadastro de agente a partir de arquivo e consulta de análise.</summary>
internal static class AnalysisEndpoints
{
    internal static IEndpointRouteBuilder MapAgentDefinitionEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/agents/from-definition", async (
                string name,
                AgentDefinitionLoader loader,
                AgentService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                var request = await loader.LoadAsync(name, cancellationToken).ConfigureAwait(false);

                var agent = await service.CreateAsync(request, actorId, cancellationToken)
                    .ConfigureAwait(false);

                return Results.Created($"/api/agents/{agent.Id}", agent);
            })
            .WithTags("Agents")
            .WithName("CreateAgentFromDefinition")
            .WithSummary("Cadastra um profissional virtual a partir de agents/<nome>/definition.json.")
            .WithDescription(
                "Agentes são configuração, não código (ADR-020). Cadastrar Helena ou Victor será " +
                "escrever outro arquivo de definição, não compilar uma classe nova. " +
                "Permissão com nome desconhecido faz a carga falhar, em vez de ser ignorada.")
            .Produces<AgentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    internal static IEndpointRouteBuilder MapAnalysisEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/demands").WithTags("Demands");

        group.MapPost("/{id:guid}/execution", async (
                Guid id,
                StartExecutionRequest request,
                DemandAnalysisService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                var result = await service.StartAsync(id, request, actorId, cancellationToken)
                    .ConfigureAwait(false);

                return Results.Accepted($"/api/demands/{id}/analysis", result);
            })
            .WithName("StartDemandExecution")
            .WithSummary("Inicia a análise técnica da demanda pelo agente atribuído.")
            .WithDescription(
                "A demanda vai para 'Analyzing' antes do trabalho começar, e a execução roda de " +
                "forma síncrona nesta requisição. Ao concluir, a demanda termina em " +
                "'AwaitingApproval' — nunca em 'Completed'. " +
                "Se faltar informação, termina em 'AwaitingInformation'; se houver impedimento, " +
                "em 'Blocked'.")
            .Produces<StartExecutionResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/{id:guid}/analysis", async (
                Guid id,
                DemandAnalysisService service,
                CancellationToken cancellationToken) =>
            Results.Ok(await service.GetAnalysesAsync(id, cancellationToken).ConfigureAwait(false)))
            .WithName("GetDemandAnalysis")
            .WithSummary("Análise técnica da demanda, com passos, ferramentas usadas e custo.")
            .WithDescription(
                "Os três juntos é o que torna a análise verificável: o texto diz o que o agente " +
                "concluiu, as chamadas de ferramenta provam o que ele leu, e o custo diz quanto " +
                "isso valeu. A estimativa vem em intervalos, com nível de confiança.")
            .Produces<DemandAnalysisListResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{id:guid}/usage", async (
                Guid id,
                DemandAnalysisService service,
                CancellationToken cancellationToken) =>
            {
                var (calls, tokens, cost) = await service
                    .GetUsageAsync(id, cancellationToken)
                    .ConfigureAwait(false);

                return Results.Ok(new { demandId = id, modelCalls = calls, tokens, cost });
            })
            .WithName("GetDemandUsage")
            .WithSummary("Consumo acumulado da demanda: chamadas ao modelo, tokens e custo.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
