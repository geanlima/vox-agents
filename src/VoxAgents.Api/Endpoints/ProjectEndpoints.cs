using VoxAgents.Api.Infrastructure;
using VoxAgents.Application.Projects;

namespace VoxAgents.Api.Endpoints;

internal static class ProjectEndpoints
{
    internal static IEndpointRouteBuilder MapProjectEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/projects").WithTags("Projects");

        group.MapPost("/", async (
                CreateProjectRequest request,
                ProjectService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                var project = await service.CreateAsync(request, actorId, cancellationToken)
                    .ConfigureAwait(false);

                return Results.Created($"/api/projects/{project.Id}", project);
            })
            .WithValidation<CreateProjectRequest>()
            .WithName("CreateProject")
            .WithSummary("Cadastra um projeto.")
            .WithDescription(
                "O envio de conteúdo do projeto a provedores externos de IA começa NÃO autorizado " +
                "e exige autorização explícita em /external-ai.")
            .Produces<ProjectResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/", async (
                ProjectService service,
                bool? includeInactive,
                CancellationToken cancellationToken) =>
            Results.Ok(await service
                .ListAsync(includeInactive ?? false, cancellationToken)
                .ConfigureAwait(false)))
            .WithName("ListProjects")
            .WithSummary("Lista os projetos cadastrados.")
            .Produces<IReadOnlyList<ProjectResponse>>();

        group.MapGet("/{id:guid}", async (
                Guid id,
                ProjectService service,
                CancellationToken cancellationToken) =>
            Results.Ok(await service.GetByIdAsync(id, cancellationToken).ConfigureAwait(false)))
            .WithName("GetProject")
            .WithSummary("Consulta um projeto com seus workspaces.")
            .Produces<ProjectResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/workspaces", async (
                Guid id,
                CreateWorkspaceRequest request,
                ProjectService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                var workspace = await service
                    .AddWorkspaceAsync(id, request, actorId, cancellationToken)
                    .ConfigureAwait(false);

                return Results.Created($"/api/projects/{id}/workspaces/{workspace.Id}", workspace);
            })
            .WithValidation<CreateWorkspaceRequest>()
            .WithName("AddProjectWorkspace")
            .WithSummary("Cadastra um diretório de código-fonte autorizado.")
            .WithDescription(
                "O caminho precisa ser absoluto, existir, não conter travessia ('..'), não ser UNC " +
                "e não ser link simbólico ou junction. É a raiz do path jail de todas as ferramentas de arquivo.")
            .Produces<WorkspaceResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/external-ai", async (
                Guid id,
                AuthorizeExternalAiRequest request,
                ProjectService service,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var actorId = ActorContext.TryGetActorId(http);

                if (actorId is null)
                {
                    return ActorContext.MissingActorResult();
                }

                return Results.Ok(await service
                    .SetExternalAiAuthorizationAsync(id, request, actorId, cancellationToken)
                    .ConfigureAwait(false));
            })
            .WithName("SetProjectExternalAiAuthorization")
            .WithSummary("Autoriza ou revoga o envio de conteúdo do projeto a provedores externos de IA.")
            .WithDescription(
                "Decisão humana, registrada com autor e data. Sem esta autorização, nenhum conteúdo " +
                "do projeto pode ser enviado a um provedor externo.")
            .Produces<ProjectResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
