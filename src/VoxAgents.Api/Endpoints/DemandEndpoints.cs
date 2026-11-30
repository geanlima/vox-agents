using VoxAgents.Api.Infrastructure;
using VoxAgents.Application.Demands;
using VoxAgents.Domain.Demands;

namespace VoxAgents.Api.Endpoints;

internal static class DemandEndpoints
{
    internal static IEndpointRouteBuilder MapDemandEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/demands").WithTags("Demands");

        group.MapPost("/", async (
                CreateDemandRequest request,
                DemandService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                var demand = await service.CreateAsync(request, actorId, cancellationToken)
                    .ConfigureAwait(false);

                return Results.Created($"/api/demands/{demand.Id}", demand);
            })
            .WithValidation<CreateDemandRequest>()
            .WithName("CreateDemand")
            .WithSummary("Cadastra uma demanda.")
            .Produces<DemandResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/", async (
                DemandService service,
                Guid? projectId,
                DemandStatus? status,
                Guid? developerAgentId,
                CancellationToken cancellationToken) =>
            Results.Ok(await service
                .ListAsync(projectId, status, developerAgentId, cancellationToken)
                .ConfigureAwait(false)))
            .WithName("ListDemands")
            .WithSummary("Lista demandas, com filtro por projeto, situação e agente.")
            .Produces<IReadOnlyList<DemandResponse>>();

        group.MapGet("/{id:guid}", async (
                Guid id,
                DemandService service,
                CancellationToken cancellationToken) =>
            Results.Ok(await service.GetByIdAsync(id, cancellationToken).ConfigureAwait(false)))
            .WithName("GetDemand")
            .WithSummary("Consulta uma demanda e as transições válidas a partir da situação atual.")
            .Produces<DemandResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{id:guid}/history", async (
                Guid id,
                DemandService service,
                CancellationToken cancellationToken) =>
            Results.Ok(await service.GetStatusHistoryAsync(id, cancellationToken).ConfigureAwait(false)))
            .WithName("GetDemandStatusHistory")
            .WithSummary("Histórico completo de transições da demanda.")
            .Produces<IReadOnlyList<DemandStatusHistoryResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/assignment", async (
                Guid id,
                AssignDemandRequest request,
                DemandService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                return Results.Ok(await service
                    .AssignAsync(id, request, actorId, cancellationToken)
                    .ConfigureAwait(false));
            })
            .WithValidation<AssignDemandRequest>()
            .WithName("AssignDemand")
            .WithSummary("Atribui a demanda a um agente desenvolvedor, e opcionalmente a tester e tech lead.")
            .Produces<DemandResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:guid}/status", async (
                Guid id,
                ChangeDemandStatusRequest request,
                DemandService service,
                CancellationToken cancellationToken) =>
            Results.Ok(await service
                .ChangeStatusAsync(id, request, cancellationToken)
                .ConfigureAwait(false)))
            .WithValidation<ChangeDemandStatusRequest>()
            .WithName("ChangeDemandStatus")
            .WithSummary("Executa uma transição de situação.")
            .WithDescription(
                "A máquina de estados é a autoridade: transição não declarada devolve 409. " +
                "Levar a demanda para Approved, Completed ou Cancelled exige ator humano, e um agente " +
                "que tente recebe 403. Ao exceder o limite de ciclos automáticos de retrabalho, " +
                "a transição é desviada para Blocked e a resposta mostra a situação alcançada de fato.")
            .Produces<DemandResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:guid}/approval", async (
                Guid id,
                ApproveDemandRequest request,
                DemandService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                return Results.Ok(await service
                    .ApproveAsync(id, request, actorId, cancellationToken)
                    .ConfigureAwait(false));
            })
            .WithName("ApproveDemand")
            .WithSummary("Registra a aprovação humana do desenvolvimento.")
            .WithDescription(
                "Exige análise técnica persistida e situação 'AwaitingApproval'. " +
                "Sem análise, devolve 409: não há o que aprovar.")
            .Produces<DemandResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:guid}/completion", async (
                Guid id,
                CompleteDemandRequest request,
                DemandService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                return Results.Ok(await service
                    .CompleteAsync(id, request, actorId, cancellationToken)
                    .ConfigureAwait(false));
            })
            .WithName("CompleteDemand")
            .WithSummary("Conclui a demanda por homologação humana.")
            .WithDescription(
                "Exige situação 'ReadyForHomologation', análise persistida e aprovação registrada. " +
                "Nenhuma demanda se conclui automaticamente.")
            .Produces<DemandResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}
