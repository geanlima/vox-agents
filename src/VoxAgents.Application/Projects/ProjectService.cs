using VoxAgents.Application.Abstractions;
using VoxAgents.Domain.Auditing;
using VoxAgents.Domain.Projects;

namespace VoxAgents.Application.Projects;

/// <summary>
/// Casos de uso de projetos e workspaces.
/// </summary>
public sealed class ProjectService(
    IProjectRepository projects,
    IDirectoryProbe directoryProbe,
    IAuditTrail auditTrail,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<ProjectResponse> CreateAsync(
        CreateProjectRequest request,
        string actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var code = request.Code.Trim().ToLowerInvariant();

        var existing = await projects.FindByCodeAsync(code, cancellationToken).ConfigureAwait(false);

        if (existing is not null)
        {
            throw new ConflictException($"Já existe um projeto com o código '{code}'.");
        }

        var now = timeProvider.GetUtcNow();

        var project = Project.Create(
            request.Name,
            request.Code,
            request.Kind,
            now,
            request.VersionControl,
            request.Description,
            request.RepositoryUrl,
            request.DefaultBranch,
            request.MaxTokensPerDemand,
            request.MaxCostPerDemand);

        projects.Add(project);

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Data, "ProjectCreated", AuditOutcome.Succeeded,
            AuditActorType.Human, actorId,
            subjectType: nameof(Project), subjectId: project.Id.ToString(),
            detail: $"Projeto '{project.Name}' ({project.Code}) criado. " +
                    $"Tipo: {project.Kind}. Envio a provedores externos de IA: não autorizado."),
            cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Map(project, []);
    }

    public async Task<ProjectResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var project = await projects.FindByIdAsync(id, cancellationToken).ConfigureAwait(false)
                      ?? throw new EntityNotFoundException(nameof(Project), id);

        var workspaces = await projects.ListWorkspacesAsync(id, cancellationToken).ConfigureAwait(false);

        return Map(project, workspaces);
    }

    public async Task<IReadOnlyList<ProjectResponse>> ListAsync(
        bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        var result = await projects.ListAsync(includeInactive, cancellationToken).ConfigureAwait(false);
        return [.. result.Select(p => Map(p, []))];
    }

    /// <summary>
    /// Cadastra um diretório autorizado.
    ///
    /// Três verificações, nesta ordem: formato (no domínio), existência e
    /// ausência de link. Um caminho relativo, inexistente ou que seja um link
    /// simbólico é recusado — ele é a raiz do path jail, e um link pode mudar de
    /// alvo depois do cadastro.
    /// </summary>
    public async Task<WorkspaceResponse> AddWorkspaceAsync(
        Guid projectId,
        CreateWorkspaceRequest request,
        string actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var project = await projects.FindByIdWithWorkspacesAsync(projectId, cancellationToken)
                          .ConfigureAwait(false)
                      ?? throw new EntityNotFoundException(nameof(Project), projectId);

        var now = timeProvider.GetUtcNow();

        // 1. Formato: absoluto, sem travessia, sem UNC, sem byte nulo.
        //    Lança InvalidWorkspacePathException, que a API traduz em 409.
        var normalizedPath = ProjectWorkspace.NormalizeRootPath(request.RootPath);

        // 2. Existência. Verificada aqui porque o domínio não faz I/O.
        if (!directoryProbe.DirectoryExists(normalizedPath))
        {
            await auditTrail.RecordAsync(AuditLog.Create(
                now, AuditCategory.Security, "WorkspaceRegistrationRejected", AuditOutcome.Denied,
                AuditActorType.Human, actorId,
                subjectType: nameof(Project), subjectId: projectId.ToString(),
                detail: $"Diretório inexistente: '{normalizedPath}'."),
                cancellationToken).ConfigureAwait(false);

            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            throw new InvalidWorkspacePathException(
                normalizedPath, "O diretório não existe. Um workspace precisa apontar para um diretório real.");
        }

        // 3. Link simbólico ou junction. O alvo pode mudar depois do cadastro e
        //    levar o path jail para fora da árvore autorizada.
        if (directoryProbe.IsReparsePoint(normalizedPath))
        {
            await auditTrail.RecordAsync(AuditLog.Create(
                now, AuditCategory.Security, "WorkspaceRegistrationRejected", AuditOutcome.Denied,
                AuditActorType.Human, actorId,
                subjectType: nameof(Project), subjectId: projectId.ToString(),
                detail: $"Caminho é link simbólico ou junction: '{normalizedPath}'."),
                cancellationToken).ConfigureAwait(false);

            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            throw new InvalidWorkspacePathException(
                normalizedPath,
                "O caminho é um link simbólico ou junction. A raiz de um workspace precisa ser um diretório real, " +
                "porque o alvo de um link pode mudar depois do cadastro.");
        }

        var workspace = ProjectWorkspace.Create(
            projectId,
            request.Name,
            normalizedPath,
            request.Purpose,
            now,
            request.DemandId,
            request.Branch,
            request.SourceCommit);

        project.AddWorkspace(workspace);

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Security, "WorkspaceRegistered", AuditOutcome.Succeeded,
            AuditActorType.Human, actorId,
            subjectType: nameof(ProjectWorkspace), subjectId: workspace.Id.ToString(),
            detail: $"Workspace '{workspace.Name}' em '{workspace.RootPath}'. " +
                    $"Finalidade: {workspace.Purpose}. Escrita permitida: {workspace.AllowsWrite}."),
            cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return MapWorkspace(workspace);
    }

    /// <summary>
    /// Autoriza ou revoga o envio de conteúdo do projeto a provedores externos de
    /// IA. Decisão humana, registrada com autor e data.
    /// </summary>
    public async Task<ProjectResponse> SetExternalAiAuthorizationAsync(
        Guid projectId,
        AuthorizeExternalAiRequest request,
        string actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var project = await projects.FindByIdAsync(projectId, cancellationToken).ConfigureAwait(false)
                      ?? throw new EntityNotFoundException(nameof(Project), projectId);

        var now = timeProvider.GetUtcNow();

        if (request.Authorize)
        {
            project.AuthorizeExternalAiProviders(now, actorId);
        }
        else
        {
            project.RevokeExternalAiProviders();
        }

        await auditTrail.RecordAsync(AuditLog.Create(
            now, AuditCategory.Security,
            request.Authorize ? "ExternalAiAuthorized" : "ExternalAiRevoked",
            AuditOutcome.Succeeded, AuditActorType.Human, actorId,
            subjectType: nameof(Project), subjectId: project.Id.ToString(),
            detail: $"Envio de conteúdo do projeto '{project.Code}' a provedores externos de IA: " +
                    $"{(request.Authorize ? "autorizado" : "revogado")}."),
            cancellationToken).ConfigureAwait(false);

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var workspaces = await projects.ListWorkspacesAsync(projectId, cancellationToken)
            .ConfigureAwait(false);

        return Map(project, workspaces);
    }

    private static ProjectResponse Map(
        Project project, IReadOnlyList<ProjectWorkspace> workspaces) => new(
        project.Id,
        project.Name,
        project.Code,
        project.Description,
        project.Kind,
        project.VersionControl,
        project.RepositoryUrl,
        project.DefaultBranch,
        project.IsActive,
        project.CreatedAt,
        project.AllowExternalAiProviders,
        project.ExternalAiAuthorizedAt,
        project.ExternalAiAuthorizedBy,
        project.MaxTokensPerDemand,
        project.MaxCostPerDemand,
        [.. workspaces.Select(MapWorkspace)]);

    private static WorkspaceResponse MapWorkspace(ProjectWorkspace w) => new(
        w.Id, w.ProjectId, w.DemandId, w.Name, w.RootPath, w.Purpose, w.AllowsWrite,
        w.IsActive, w.CreatedAt, w.ClosedAt, w.Branch, w.SourceCommit);
}
