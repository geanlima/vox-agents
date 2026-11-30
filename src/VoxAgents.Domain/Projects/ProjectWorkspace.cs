using VoxAgents.Domain.Abstractions;

namespace VoxAgents.Domain.Projects;

/// <summary>Finalidade de um workspace.</summary>
public enum WorkspacePurpose
{
    /// <summary>Árvore de código-fonte autorizada para leitura. Nunca escrita.</summary>
    SourceReadOnly,

    /// <summary>Ambiente isolado de uma demanda, onde a escrita é permitida (Sprint 02).</summary>
    DemandIsolated
}

/// <summary>
/// Diretório autorizado onde um agente pode operar. Fora dele, nada.
///
/// Esta entidade é a raiz do <i>path jail</i>: toda ferramenta de arquivo
/// canonicaliza o caminho pedido e verifica contenção em
/// <see cref="RootPath"/> antes de qualquer operação.
///
/// A validação aqui é de <b>formato</b>: absoluto, sem travessia, sem UNC. A
/// existência do diretório é verificada na camada de aplicação, que tem acesso
/// ao sistema de arquivos — o domínio não faz I/O.
/// </summary>
public sealed class ProjectWorkspace
{
    public const int RootPathMaxLength = 400;
    public const int NameMaxLength = 200;

    private ProjectWorkspace()
    {
        // Construtor para materialização pelo EF Core.
    }

    public Guid Id { get; private set; }

    public Guid ProjectId { get; private set; }

    /// <summary>Demanda dona do workspace, quando for isolado por demanda.</summary>
    public Guid? DemandId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>Caminho absoluto canonicalizado. Raiz do path jail.</summary>
    public string RootPath { get; private set; } = string.Empty;

    public WorkspacePurpose Purpose { get; private set; }

    /// <summary>
    /// Escrita permitida neste workspace. Falso para
    /// <see cref="WorkspacePurpose.SourceReadOnly"/> e não há como mudar isso:
    /// a propriedade é derivada da finalidade.
    /// </summary>
    public bool AllowsWrite => Purpose == WorkspacePurpose.DemandIsolated;

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>Branch de trabalho, quando houver.</summary>
    public string? Branch { get; private set; }

    /// <summary>Commit de origem, para rastrear de onde o workspace partiu.</summary>
    public string? SourceCommit { get; private set; }

    public static ProjectWorkspace Create(
        Guid projectId,
        string name,
        string rootPath,
        WorkspacePurpose purpose,
        DateTimeOffset createdAt,
        Guid? demandId = null,
        string? branch = null,
        string? sourceCommit = null)
    {
        if (projectId == Guid.Empty)
        {
            throw new ArgumentException("ProjectId é obrigatório.", nameof(projectId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var normalized = NormalizeRootPath(rootPath);

        if (purpose == WorkspacePurpose.DemandIsolated && demandId is null)
        {
            throw new ArgumentException(
                "Um workspace isolado por demanda exige DemandId.", nameof(demandId));
        }

        if (purpose == WorkspacePurpose.SourceReadOnly && demandId is not null)
        {
            throw new ArgumentException(
                "Um workspace de código-fonte somente leitura não pertence a uma demanda.",
                nameof(demandId));
        }

        return new ProjectWorkspace
        {
            Id = Guid.CreateVersion7(),
            ProjectId = projectId,
            DemandId = demandId,
            Name = name.Trim(),
            RootPath = normalized,
            Purpose = purpose,
            IsActive = true,
            CreatedAt = createdAt.ToUniversalTime(),
            Branch = string.IsNullOrWhiteSpace(branch) ? null : branch.Trim(),
            SourceCommit = string.IsNullOrWhiteSpace(sourceCommit) ? null : sourceCommit.Trim()
        };
    }

    /// <summary>
    /// Valida e normaliza o caminho raiz.
    ///
    /// Rejeita, nesta ordem: vazio, caminho relativo, travessia (<c>..</c>), UNC,
    /// byte nulo e comprimento excessivo. Cada rejeição corresponde a um vetor de
    /// escape documentado em docs/SECURITY.md.
    /// </summary>
    public static string NormalizeRootPath(string rootPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);

        var value = rootPath.Trim();

        if (value.Contains('\0', StringComparison.Ordinal))
        {
            throw new InvalidWorkspacePathException(value, "O caminho contém byte nulo.");
        }

        if (value.Length > RootPathMaxLength)
        {
            throw new InvalidWorkspacePathException(
                value, $"O caminho excede {RootPathMaxLength} caracteres.");
        }

        // UNC: a plataforma não opera em compartilhamento de rede. O conteúdo pode
        // mudar sob nossos pés e a canonicalização não é confiável ali.
        if (value.StartsWith(@"\\", StringComparison.Ordinal)
            || value.StartsWith("//", StringComparison.Ordinal))
        {
            throw new InvalidWorkspacePathException(
                value, "Caminhos UNC não são permitidos como raiz de workspace.");
        }

        // Travessia antes mesmo de canonicalizar: um caminho declarado com '..'
        // é um pedido suspeito, mesmo que resolva para dentro do workspace.
        var segments = value.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);

        if (segments.Any(s => s == ".."))
        {
            throw new InvalidWorkspacePathException(
                value, "O caminho contém travessia de diretório ('..').");
        }

        if (!Path.IsPathFullyQualified(value))
        {
            throw new InvalidWorkspacePathException(
                value,
                "É exigido um caminho absoluto e totalmente qualificado, por exemplo 'D:\\VoxAgents\\workspaces\\projeto'.");
        }

        // Canonicaliza e remove a barra final, para que a comparação de contenção
        // do path jail seja textualmente estável.
        var full = Path.GetFullPath(value);

        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public void Close(DateTimeOffset at)
    {
        IsActive = false;
        ClosedAt = at.ToUniversalTime();
    }
}

/// <summary>Caminho de workspace recusado pela validação de formato.</summary>
public sealed class InvalidWorkspacePathException(string path, string reason)
    : DomainException($"Caminho de workspace inválido: '{path}'. {reason}");
