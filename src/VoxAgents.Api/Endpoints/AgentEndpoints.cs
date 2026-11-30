using VoxAgents.Api.Infrastructure;
using VoxAgents.Application.Agents;
using VoxAgents.Domain.Agents;

namespace VoxAgents.Api.Endpoints;

internal static class AgentEndpoints
{
    internal static IEndpointRouteBuilder MapAgentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/agents").WithTags("Agents");

        group.MapPost("/", async (
                CreateAgentRequest request,
                AgentService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                var agent = await service.CreateAsync(request, actorId, cancellationToken)
                    .ConfigureAwait(false);

                return Results.Created($"/api/agents/{agent.Id}", agent);
            })
            .WithValidation<CreateAgentRequest>()
            .WithName("CreateAgent")
            .WithSummary("Cadastra um profissional virtual.")
            .WithDescription(
                "Um agente é configuração, não código: não existe tipo específico por agente. " +
                "Permissões de escrita concedidas aqui ficam auditadas individualmente.")
            .Produces<AgentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/", async (
                AgentService service,
                bool? includeDisabled,
                CancellationToken cancellationToken) =>
            Results.Ok(await service
                .ListAsync(includeDisabled ?? false, cancellationToken)
                .ConfigureAwait(false)))
            .WithName("ListAgents")
            .WithSummary("Lista os agentes cadastrados.")
            .Produces<IReadOnlyList<AgentResponse>>();

        group.MapGet("/{id:guid}", async (
                Guid id,
                AgentService service,
                CancellationToken cancellationToken) =>
            Results.Ok(await service.GetByIdAsync(id, cancellationToken).ConfigureAwait(false)))
            .WithName("GetAgent")
            .WithSummary("Consulta um agente, com competências, permissões e indicadores.")
            .Produces<AgentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/permissions", async (
                Guid id,
                GrantPermissionRequest request,
                AgentService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                return Results.Ok(await service
                    .GrantPermissionAsync(id, request, actorId, cancellationToken)
                    .ConfigureAwait(false));
            })
            .WithValidation<GrantPermissionRequest>()
            .WithName("GrantAgentPermission")
            .WithSummary("Concede uma permissão a um agente.")
            .WithDescription(
                "Só o gestor humano concede permissões. Não existe ferramenta que conceda permissão, " +
                "e por isso nenhum agente consegue ampliar as próprias permissões.")
            .Produces<AgentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{id:guid}/permissions/{kind}", async (
                Guid id,
                AgentPermissionKind kind,
                AgentService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                return Results.Ok(await service
                    .RevokePermissionAsync(id, kind, actorId, cancellationToken)
                    .ConfigureAwait(false));
            })
            .WithName("RevokeAgentPermission")
            .WithSummary("Revoga uma permissão de um agente.")
            .Produces<AgentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/enabled", async (
                Guid id,
                bool enabled,
                AgentService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                return Results.Ok(await service
                    .SetEnabledAsync(id, enabled, actorId, cancellationToken)
                    .ConfigureAwait(false));
            })
            .WithName("SetAgentEnabled")
            .WithSummary("Ativa ou desativa um agente.")
            .Produces<AgentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
