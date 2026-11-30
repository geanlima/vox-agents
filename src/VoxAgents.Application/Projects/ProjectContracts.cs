using FluentValidation;
using VoxAgents.Domain.Projects;

namespace VoxAgents.Application.Projects;

public sealed record CreateProjectRequest(
    string Name,
    string Code,
    ProjectKind Kind,
    VersionControlKind VersionControl = VersionControlKind.None,
    string? Description = null,
    string? RepositoryUrl = null,
    string? DefaultBranch = null,
    long? MaxTokensPerDemand = null,
    decimal? MaxCostPerDemand = null);

/// <summary>
/// Cadastro de um diretório autorizado.
///
/// <see cref="Purpose"/> decide se a escrita é permitida, e não há como
/// contrariar isso depois: a propriedade é derivada no domínio.
/// </summary>
public sealed record CreateWorkspaceRequest(
    string Name,
    string RootPath,
    WorkspacePurpose Purpose = WorkspacePurpose.SourceReadOnly,
    Guid? DemandId = null,
    string? Branch = null,
    string? SourceCommit = null);

public sealed record AuthorizeExternalAiRequest(bool Authorize);

public sealed record WorkspaceResponse(
    Guid Id,
    Guid ProjectId,
    Guid? DemandId,
    string Name,
    string RootPath,
    WorkspacePurpose Purpose,
    bool AllowsWrite,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ClosedAt,
    string? Branch,
    string? SourceCommit);

public sealed record ProjectResponse(
    Guid Id,
    string Name,
    string Code,
    string? Description,
    ProjectKind Kind,
    VersionControlKind VersionControl,
    string? RepositoryUrl,
    string? DefaultBranch,
    bool IsActive,
    DateTimeOffset CreatedAt,
    bool AllowExternalAiProviders,
    DateTimeOffset? ExternalAiAuthorizedAt,
    string? ExternalAiAuthorizedBy,
    long? MaxTokensPerDemand,
    decimal? MaxCostPerDemand,
    IReadOnlyList<WorkspaceResponse> Workspaces);

internal sealed class CreateProjectRequestValidator : AbstractValidator<CreateProjectRequest>
{
    public CreateProjectRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Project.NameMaxLength);

        RuleFor(x => x.Code)
            .NotEmpty()
            .MaximumLength(Project.CodeMaxLength)
            .Matches("^[A-Za-z0-9_-]+$")
            .WithMessage(
                "Code aceita apenas letras, dígitos, '-' e '_': ele é usado em nomes de diretório e de branch.");

        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.VersionControl).IsInEnum();
        RuleFor(x => x.Description).MaximumLength(Project.DescriptionMaxLength);
        RuleFor(x => x.RepositoryUrl).MaximumLength(Project.RepositoryUrlMaxLength);
        RuleFor(x => x.DefaultBranch).MaximumLength(Project.BranchMaxLength);

        RuleFor(x => x.RepositoryUrl)
            .NotEmpty()
            .When(x => x.VersionControl != VersionControlKind.None)
            .WithMessage("RepositoryUrl é obrigatório quando há controle de versão.");

        RuleFor(x => x.MaxTokensPerDemand).GreaterThan(0).When(x => x.MaxTokensPerDemand.HasValue);
        RuleFor(x => x.MaxCostPerDemand).GreaterThan(0).When(x => x.MaxCostPerDemand.HasValue);
    }
}

internal sealed class CreateWorkspaceRequestValidator : AbstractValidator<CreateWorkspaceRequest>
{
    public CreateWorkspaceRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(ProjectWorkspace.NameMaxLength);

        RuleFor(x => x.RootPath)
            .NotEmpty()
            .MaximumLength(ProjectWorkspace.RootPathMaxLength);

        RuleFor(x => x.Purpose).IsInEnum();

        RuleFor(x => x.DemandId)
            .NotNull()
            .When(x => x.Purpose == WorkspacePurpose.DemandIsolated)
            .WithMessage("Um workspace isolado por demanda exige DemandId.");

        RuleFor(x => x.DemandId)
            .Null()
            .When(x => x.Purpose == WorkspacePurpose.SourceReadOnly)
            .WithMessage("Um workspace de código-fonte somente leitura não pertence a uma demanda.");

        RuleFor(x => x.Branch).MaximumLength(200);
        RuleFor(x => x.SourceCommit).MaximumLength(64);
    }
}
