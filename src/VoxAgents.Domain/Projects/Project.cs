using VoxAgents.Domain.Abstractions;

namespace VoxAgents.Domain.Projects;

/// <summary>Tecnologia principal de um projeto.</summary>
public enum ProjectKind
{
    PowerBuilder,
    DotNet,
    Angular,
    Database,
    Other
}

/// <summary>Sistema de controle de versão do projeto.</summary>
public enum VersionControlKind
{
    None,
    Git,
    Svn
}

/// <summary>
/// Projeto de software sob gestão da plataforma.
///
/// <see cref="AllowExternalAiProviders"/> é o ponto mais importante desta
/// entidade: enviar código empresarial a um provedor externo exige autorização
/// <b>por projeto</b>, registrada, não presumida (especificação, item 18, regra 14).
/// O padrão é não autorizado.
/// </summary>
public sealed class Project
{
    public const int NameMaxLength = 200;
    public const int CodeMaxLength = 40;
    public const int DescriptionMaxLength = 8000;
    public const int RepositoryUrlMaxLength = 500;
    public const int BranchMaxLength = 200;

    private readonly List<ProjectWorkspace> _workspaces = [];

    private Project()
    {
        // Construtor para materialização pelo EF Core.
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>Código curto e único, usado em caminhos e relatórios.</summary>
    public string Code { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public ProjectKind Kind { get; private set; }

    public VersionControlKind VersionControl { get; private set; }

    public string? RepositoryUrl { get; private set; }

    public string? DefaultBranch { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// Autorização explícita para enviar conteúdo deste projeto a provedores
    /// externos de IA. Falso por padrão.
    /// </summary>
    public bool AllowExternalAiProviders { get; private set; }

    public DateTimeOffset? ExternalAiAuthorizedAt { get; private set; }

    public string? ExternalAiAuthorizedBy { get; private set; }

    /// <summary>Teto de tokens por demanda deste projeto. Nulo herda o do agente.</summary>
    public long? MaxTokensPerDemand { get; private set; }

    /// <summary>Teto financeiro por demanda deste projeto.</summary>
    public decimal? MaxCostPerDemand { get; private set; }

    public IReadOnlyCollection<ProjectWorkspace> Workspaces => _workspaces;

    public static Project Create(
        string name,
        string code,
        ProjectKind kind,
        DateTimeOffset createdAt,
        VersionControlKind versionControl = VersionControlKind.None,
        string? description = null,
        string? repositoryUrl = null,
        string? defaultBranch = null,
        long? maxTokensPerDemand = null,
        decimal? maxCostPerDemand = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        if (name.Length > NameMaxLength)
        {
            throw new ArgumentException($"Name excede {NameMaxLength} caracteres.", nameof(name));
        }

        var normalizedCode = code.Trim().ToLowerInvariant();

        if (normalizedCode.Length > CodeMaxLength)
        {
            throw new ArgumentException($"Code excede {CodeMaxLength} caracteres.", nameof(code));
        }

        // O código entra em nome de diretório e de branch, então precisa ser seguro.
        if (!normalizedCode.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw new ArgumentException(
                "Code aceita apenas letras ASCII, dígitos, '-' e '_': ele é usado em nomes de diretório e de branch.",
                nameof(code));
        }

        if (versionControl != VersionControlKind.None && string.IsNullOrWhiteSpace(repositoryUrl))
        {
            throw new ArgumentException(
                $"RepositoryUrl é obrigatório quando VersionControl é '{versionControl}'.",
                nameof(repositoryUrl));
        }

        if (maxTokensPerDemand is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxTokensPerDemand), "Deve ser maior que zero.");
        }

        if (maxCostPerDemand is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxCostPerDemand), "Deve ser maior que zero.");
        }

        return new Project
        {
            Id = Guid.CreateVersion7(),
            Name = name.Trim(),
            Code = normalizedCode,
            Description = description,
            Kind = kind,
            VersionControl = versionControl,
            RepositoryUrl = string.IsNullOrWhiteSpace(repositoryUrl) ? null : repositoryUrl.Trim(),
            DefaultBranch = string.IsNullOrWhiteSpace(defaultBranch) ? null : defaultBranch.Trim(),
            IsActive = true,
            CreatedAt = createdAt.ToUniversalTime(),
            AllowExternalAiProviders = false,
            MaxTokensPerDemand = maxTokensPerDemand,
            MaxCostPerDemand = maxCostPerDemand
        };
    }

    /// <summary>
    /// Autoriza o envio de conteúdo deste projeto a provedores externos de IA.
    /// Ato humano, registrado com autor e data.
    /// </summary>
    public void AuthorizeExternalAiProviders(DateTimeOffset at, string authorizedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authorizedBy);

        AllowExternalAiProviders = true;
        ExternalAiAuthorizedAt = at.ToUniversalTime();
        ExternalAiAuthorizedBy = authorizedBy.Trim();
    }

    /// <summary>Revoga a autorização. Efeito imediato nas próximas execuções.</summary>
    public void RevokeExternalAiProviders()
    {
        AllowExternalAiProviders = false;
        ExternalAiAuthorizedAt = null;
        ExternalAiAuthorizedBy = null;
    }

    public void AddWorkspace(ProjectWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);

        if (workspace.ProjectId != Id)
        {
            throw new ArgumentException("O workspace pertence a outro projeto.", nameof(workspace));
        }

        if (_workspaces.Any(w => string.Equals(
                w.RootPath, workspace.RootPath, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DuplicateWorkspaceException(workspace.RootPath);
        }

        _workspaces.Add(workspace);
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}

/// <summary>Dois workspaces do mesmo projeto apontando para o mesmo diretório.</summary>
public sealed class DuplicateWorkspaceException(string rootPath)
    : DomainException($"Já existe um workspace cadastrado para o diretório '{rootPath}'.");
