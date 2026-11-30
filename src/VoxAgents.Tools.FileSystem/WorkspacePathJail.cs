namespace VoxAgents.Tools.FileSystem;

/// <summary>Caminho resolvido e comprovadamente contido no workspace.</summary>
/// <param name="FullPath">Caminho absoluto canonicalizado.</param>
/// <param name="RelativePath">Caminho relativo à raiz, com separador normalizado.</param>
public sealed record ResolvedWorkspacePath(string FullPath, string RelativePath);

/// <summary>Tentativa de acesso fora do workspace autorizado.</summary>
public sealed class PathJailViolationException(string requestedPath, string reason)
    : Exception($"Acesso recusado a '{requestedPath}'. {reason}")
{
    public string RequestedPath { get; } = requestedPath;

    public string Reason { get; } = reason;
}

/// <summary>
/// O <i>path jail</i>: garante que uma operação de arquivo fique contida na raiz
/// autorizada.
///
/// A ordem das verificações é deliberada e vai do mais barato ao mais caro, mas o
/// que importa é que <b>nenhuma</b> delas pode ser omitida:
///
/// <list type="number">
///   <item>byte nulo — trunca caminho em APIs nativas;</item>
///   <item>UNC — compartilhamento de rede não é canonicalizável com confiança;</item>
///   <item>caractere inválido de caminho;</item>
///   <item>canonicalização, que resolve <c>..</c>, <c>.</c> e separadores mistos;</item>
///   <item>contenção textual na raiz canonicalizada;</item>
///   <item>ponto de nova análise em <b>qualquer</b> segmento entre a raiz e o alvo.</item>
/// </list>
///
/// A sexta é a que quase sempre falta. Verificar apenas o alvo deixa passar uma
/// junction no meio do caminho: <c>&lt;raiz&gt;\sub\link\arquivo.srw</c> passa na
/// contenção textual e lê de fora da árvore. Por isso a verificação sobe segmento
/// por segmento até a raiz.
///
/// Comparação textual sem acentuação de cultura e sem sensibilidade a
/// maiúsculas, porque é o comportamento do sistema de arquivos do Windows: tratar
/// <c>C:\Fontes</c> e <c>c:\fontes</c> como diferentes criaria um escape trivial.
/// </summary>
public static class WorkspacePathJail
{
    private static readonly char[] Separators =
        [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    /// <summary>
    /// Resolve um caminho pedido contra a raiz autorizada.
    /// </summary>
    /// <param name="workspaceRoot">
    /// Raiz autorizada, absoluta e canonicalizada (como gravada em
    /// <c>project_workspace.root_path</c>).
    /// </param>
    /// <param name="requestedPath">
    /// Caminho pedido. Relativo à raiz, ou absoluto desde que contido nela.
    /// Vazio ou "." significam a própria raiz.
    /// </param>
    /// <exception cref="PathJailViolationException">
    /// Qualquer violação. A mensagem diz qual.
    /// </exception>
    public static ResolvedWorkspacePath Resolve(string workspaceRoot, string? requestedPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);

        if (!Path.IsPathFullyQualified(workspaceRoot))
        {
            throw new PathJailViolationException(
                requestedPath ?? string.Empty,
                "A raiz do workspace precisa ser um caminho absoluto. Isto é erro de configuração, não do pedido.");
        }

        var root = Path.GetFullPath(workspaceRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        var requested = requestedPath?.Trim() ?? string.Empty;

        // Vazio e "." são a própria raiz. Não é escape, é o caso trivial.
        if (requested.Length == 0 || requested == ".")
        {
            EnsureNoReparsePointInChain(root, root, requested);
            return new ResolvedWorkspacePath(root, string.Empty);
        }

        if (requested.Contains('\0', StringComparison.Ordinal))
        {
            throw new PathJailViolationException(
                requested, "O caminho contém byte nulo, que trunca caminhos em APIs nativas.");
        }

        if (requested.StartsWith(@"\\", StringComparison.Ordinal)
            || requested.StartsWith("//", StringComparison.Ordinal))
        {
            throw new PathJailViolationException(
                requested,
                "Caminhos UNC não são permitidos: o conteúdo pode mudar sob a plataforma e a canonicalização não é confiável.");
        }

        if (requested.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            throw new PathJailViolationException(requested, "O caminho contém caractere inválido.");
        }

        // Caminho absoluto só é aceito se já apontar para dentro da raiz. Recusar
        // antes de combinar dá mensagem melhor que deixar a contenção pegar.
        if (Path.IsPathRooted(requested))
        {
            var absolute = SafeGetFullPath(requested);

            if (!IsContained(root, absolute))
            {
                throw new PathJailViolationException(
                    requested,
                    $"Caminho absoluto fora do workspace autorizado ('{root}').");
            }

            return Finish(root, absolute, requested);
        }

        var combined = SafeGetFullPath(Path.Combine(root, requested));

        // A canonicalização já resolveu '..'. Se ainda está fora, era travessia.
        if (!IsContained(root, combined))
        {
            throw new PathJailViolationException(
                requested,
                $"O caminho sai do workspace autorizado ('{root}') por travessia de diretório.");
        }

        return Finish(root, combined, requested);
    }

    private static ResolvedWorkspacePath Finish(string root, string fullPath, string requested)
    {
        EnsureNoReparsePointInChain(root, fullPath, requested);

        var relative = fullPath.Length == root.Length
            ? string.Empty
            : fullPath[(root.Length + 1)..].Replace(
                Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);

        return new ResolvedWorkspacePath(fullPath, relative);
    }

    private static string SafeGetFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException
                                      or PathTooLongException or IOException)
        {
            throw new PathJailViolationException(
                path, $"O caminho não pôde ser canonicalizado ({ex.GetType().Name}).");
        }
    }

    private static bool IsContained(string root, string candidate)
    {
        if (string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // O separador no prefixo é essencial: sem ele, 'C:\fontes-outro' passaria
        // como contido em 'C:\fontes'.
        var prefix = root + Path.DirectorySeparatorChar;

        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Sobe do alvo até a raiz recusando qualquer ponto de nova análise (junction
    /// ou link simbólico) no caminho.
    ///
    /// Verificar só o alvo deixaria passar um link no meio da árvore, que é o
    /// escape mais fácil de montar e o mais difícil de notar.
    /// </summary>
    private static void EnsureNoReparsePointInChain(string root, string fullPath, string requested)
    {
        var current = fullPath;

        while (true)
        {
            if (IsReparsePoint(current, out var inspectionFailed))
            {
                var what = string.Equals(current, fullPath, StringComparison.OrdinalIgnoreCase)
                    ? "O caminho é um link simbólico ou junction"
                    : $"Há um link simbólico ou junction no caminho ('{current}')";

                throw new PathJailViolationException(
                    requested,
                    $"{what}. O alvo de um link pode estar fora do workspace e pode mudar depois do cadastro.");
            }

            if (inspectionFailed)
            {
                throw new PathJailViolationException(
                    requested,
                    $"Não foi possível inspecionar '{current}' para verificar links. Na dúvida, o acesso é recusado.");
            }

            if (string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var parent = Path.GetDirectoryName(current);

            if (string.IsNullOrEmpty(parent) || parent.Length < root.Length)
            {
                // Chegou acima da raiz sem encontrá-la: a contenção já deveria ter
                // barrado, então isto é defesa em profundidade.
                throw new PathJailViolationException(
                    requested, "A verificação de links subiu acima da raiz do workspace.");
            }

            current = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    private static bool IsReparsePoint(string path, out bool inspectionFailed)
    {
        inspectionFailed = false;

        try
        {
            // Um caminho que ainda não existe não pode ser um link. A existência é
            // problema da ferramenta, não do jail.
            if (Directory.Exists(path))
            {
                var info = new DirectoryInfo(path);
                return info.LinkTarget is not null
                       || info.Attributes.HasFlag(FileAttributes.ReparsePoint);
            }

            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                return info.LinkTarget is not null
                       || info.Attributes.HasFlag(FileAttributes.ReparsePoint);
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or ArgumentException or NotSupportedException)
        {
            inspectionFailed = true;
            return false;
        }
    }
}
