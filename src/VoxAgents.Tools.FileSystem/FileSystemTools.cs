using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using VoxAgents.Application.Tools;
using VoxAgents.Domain.Agents;

namespace VoxAgents.Tools.FileSystem;

/// <summary>
/// Base das ferramentas de arquivo.
///
/// Concentra a desserialização de parâmetros e a resolução pelo path jail. Uma
/// ferramenta que resolvesse o caminho por conta própria seria a ferramenta que,
/// um dia, esqueceria de resolver.
/// </summary>
public abstract class FileSystemToolBase : IAgentTool
{
    protected static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public abstract ToolDescriptor Descriptor { get; }

    public async Task<ToolResult> ExecuteAsync(
        string parametersJson,
        ToolCallContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            return await ExecuteCoreAsync(parametersJson, context, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PathJailViolationException ex)
        {
            // Violação de path jail é recusa de segurança, não erro de execução.
            // O modelo precisa entender que não deve insistir.
            return ToolResult.Denied(ex.Message);
        }
        catch (JsonException ex)
        {
            return ToolResult.Failed(
                $"Parâmetros inválidos para '{Descriptor.Name}': {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ToolResult.Failed(
                $"Falha de acesso ao sistema de arquivos ({ex.GetType().Name}).");
        }
    }

    protected abstract Task<ToolResult> ExecuteCoreAsync(
        string parametersJson, ToolCallContext context, CancellationToken cancellationToken);

    protected static T ParseParameters<T>(string parametersJson) where T : class, new()
    {
        if (string.IsNullOrWhiteSpace(parametersJson) || parametersJson.Trim() == "{}")
        {
            return new T();
        }

        return JsonSerializer.Deserialize<T>(parametersJson, JsonOptions)
               ?? throw new JsonException("Os parâmetros desserializaram para nulo.");
    }

    protected static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    protected static ResolvedWorkspacePath Resolve(ToolCallContext context, string? path) =>
        WorkspacePathJail.Resolve(context.WorkspaceRootPath, path);
}

// --- list_directory ------------------------------------------------------

public sealed class ListDirectoryParameters
{
    public string? Path { get; set; }
}

public sealed record DirectoryEntry(
    string Name, string RelativePath, bool IsDirectory, long? SizeBytes, DateTimeOffset ModifiedAt);

public sealed record ListDirectoryResult(
    string Path, int DirectoryCount, int FileCount, IReadOnlyList<DirectoryEntry> Entries, bool Truncated);

/// <summary>Lista o conteúdo de um diretório do workspace.</summary>
public sealed class ListDirectoryTool : FileSystemToolBase
{
    public const int MaxEntries = 500;

    public override ToolDescriptor Descriptor { get; } = new()
    {
        Name = "list_directory",
        Description =
            "Lista arquivos e subdiretórios de um caminho do workspace. " +
            "O caminho é relativo à raiz do workspace; vazio significa a raiz. " +
            $"No máximo {MaxEntries} entradas por chamada.",
        Category = "FileSystem",
        InputSchemaJson = """
            {
              "type": "object",
              "properties": {
                "path": { "type": "string", "description": "Caminho relativo à raiz. Vazio = raiz." }
              },
              "additionalProperties": false
            }
            """,
        OutputSchemaJson = """
            {
              "type": "object",
              "properties": {
                "path": { "type": "string" },
                "directoryCount": { "type": "integer" },
                "fileCount": { "type": "integer" },
                "entries": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "name": { "type": "string" },
                      "relativePath": { "type": "string" },
                      "isDirectory": { "type": "boolean" },
                      "sizeBytes": { "type": ["integer", "null"] },
                      "modifiedAt": { "type": "string" }
                    },
                    "required": ["name", "relativePath", "isDirectory", "modifiedAt"]
                  }
                },
                "truncated": { "type": "boolean" }
              },
              "required": ["path", "directoryCount", "fileCount", "entries", "truncated"]
            }
            """,
        RequiredPermission = AgentPermissionKind.FileSystemList,
        IsWriteOperation = false,
        AuditPolicy = ToolAuditPolicy.ParametersAndResultPreview,
        Timeout = TimeSpan.FromSeconds(30)
    };

    protected override Task<ToolResult> ExecuteCoreAsync(
        string parametersJson, ToolCallContext context, CancellationToken cancellationToken)
    {
        var parameters = ParseParameters<ListDirectoryParameters>(parametersJson);
        var resolved = Resolve(context, parameters.Path);

        if (!Directory.Exists(resolved.FullPath))
        {
            return Task.FromResult(ToolResult.NotFound(
                $"O diretório '{resolved.RelativePath}' não existe no workspace."));
        }

        var entries = new List<DirectoryEntry>();
        var truncated = false;
        var directories = 0;
        var files = 0;

        foreach (var path in Directory.EnumerateFileSystemEntries(resolved.FullPath))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var isDirectory = Directory.Exists(path);

            if (isDirectory)
            {
                directories++;
            }
            else
            {
                files++;
            }

            if (entries.Count >= MaxEntries)
            {
                truncated = true;
                continue;
            }

            var info = new FileInfo(path);

            entries.Add(new DirectoryEntry(
                Path.GetFileName(path),
                Path.Combine(resolved.RelativePath, Path.GetFileName(path)),
                isDirectory,
                isDirectory ? null : info.Length,
                info.LastWriteTimeUtc));
        }

        var result = new ListDirectoryResult(
            resolved.RelativePath, directories, files,
            [.. entries.OrderByDescending(e => e.IsDirectory).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)],
            truncated);

        return Task.FromResult(ToolResult.Success(Serialize(result), truncated));
    }
}

// --- find_files ----------------------------------------------------------

public sealed class FindFilesParameters
{
    /// <summary>Padrão glob, por exemplo "*.srw" ou "w_cadastro*".</summary>
    public string Pattern { get; set; } = "*";

    public string? Path { get; set; }

    public bool Recursive { get; set; } = true;
}

public sealed record FindFilesResult(
    string Pattern, string Path, int TotalFound, IReadOnlyList<string> Matches, bool Truncated);

/// <summary>Procura arquivos por padrão de nome.</summary>
public sealed class FindFilesTool : FileSystemToolBase
{
    public const int MaxResults = 500;

    public override ToolDescriptor Descriptor { get; } = new()
    {
        Name = "find_files",
        Description =
            "Procura arquivos por padrão de nome (glob) dentro do workspace. " +
            $"Devolve no máximo {MaxResults} caminhos relativos. " +
            "Use antes de ler: localizar é muito mais barato que ler.",
        Category = "FileSystem",
        InputSchemaJson = """
            {
              "type": "object",
              "properties": {
                "pattern": { "type": "string", "description": "Glob, ex.: *.srw" },
                "path": { "type": "string", "description": "Subdiretório inicial. Vazio = raiz." },
                "recursive": { "type": "boolean", "default": true }
              },
              "additionalProperties": false
            }
            """,
        OutputSchemaJson = """
            {
              "type": "object",
              "properties": {
                "pattern": { "type": "string" },
                "path": { "type": "string" },
                "totalFound": { "type": "integer" },
                "matches": { "type": "array", "items": { "type": "string" } },
                "truncated": { "type": "boolean" }
              },
              "required": ["pattern", "path", "totalFound", "matches", "truncated"]
            }
            """,
        RequiredPermission = AgentPermissionKind.FileSystemSearch,
        IsWriteOperation = false,
        Timeout = TimeSpan.FromSeconds(60)
    };

    protected override Task<ToolResult> ExecuteCoreAsync(
        string parametersJson, ToolCallContext context, CancellationToken cancellationToken)
    {
        var parameters = ParseParameters<FindFilesParameters>(parametersJson);

        var pattern = string.IsNullOrWhiteSpace(parameters.Pattern) ? "*" : parameters.Pattern.Trim();

        // Um glob com separador de diretório permitiria sair da raiz da busca.
        if (pattern.IndexOfAny(['\\', '/']) >= 0 || pattern.Contains("..", StringComparison.Ordinal))
        {
            return Task.FromResult(ToolResult.Denied(
                "O padrão aceita apenas nome de arquivo, sem separador de diretório nem '..'. " +
                "Para buscar em um subdiretório, use o parâmetro 'path'."));
        }

        var resolved = Resolve(context, parameters.Path);

        if (!Directory.Exists(resolved.FullPath))
        {
            return Task.FromResult(ToolResult.NotFound(
                $"O diretório '{resolved.RelativePath}' não existe no workspace."));
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = parameters.Recursive,
            MatchCasing = MatchCasing.CaseInsensitive,

            // Não seguir links: o path jail recusaria o acesso depois, mas
            // atravessá-los aqui já custaria tempo e exporia nomes de fora.
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
            IgnoreInaccessible = true
        };

        var matches = new List<string>();
        var total = 0;

        foreach (var file in Directory.EnumerateFiles(resolved.FullPath, pattern, options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            total++;

            if (matches.Count < MaxResults)
            {
                matches.Add(Path.GetRelativePath(context.WorkspaceRootPath, file));
            }
        }

        var truncated = total > matches.Count;

        var result = new FindFilesResult(
            pattern, resolved.RelativePath, total,
            [.. matches.OrderBy(m => m, StringComparer.OrdinalIgnoreCase)], truncated);

        return Task.FromResult(ToolResult.Success(Serialize(result), truncated));
    }
}

// --- read_file -----------------------------------------------------------

public sealed class ReadFileParameters
{
    public string Path { get; set; } = string.Empty;

    /// <summary>Primeira linha a ler, começando em 1.</summary>
    public int? StartLine { get; set; }

    public int? LineCount { get; set; }
}

public sealed record ReadFileResult(
    string RelativePath,
    string Encoding,
    long SizeBytes,
    int TotalLines,
    int StartLine,
    int ReturnedLines,
    string Content,
    bool Truncated);

/// <summary>
/// Lê um arquivo de texto do workspace, com faixa de linhas opcional.
///
/// Recusa binário por extensão e por assinatura (ADR-007) e informa o encoding
/// detectado, para que uma eventual reescrita preserve o formato original.
/// </summary>
public sealed class ReadFileTool : FileSystemToolBase
{
    public const int MaxLinesPerCall = 2000;

    public override ToolDescriptor Descriptor { get; } = new()
    {
        Name = "read_file",
        Description =
            "Lê um arquivo de texto do workspace. Aceita faixa de linhas (startLine, lineCount) " +
            $"e devolve no máximo {MaxLinesPerCall} linhas por chamada. " +
            "Arquivos binários, inclusive bibliotecas do PowerBuilder (.pbl, .pbd), são recusados: " +
            "objetos dentro deles exigem exportação por ferramenta oficial.",
        Category = "FileSystem",
        InputSchemaJson = """
            {
              "type": "object",
              "properties": {
                "path": { "type": "string", "description": "Caminho relativo à raiz do workspace." },
                "startLine": { "type": "integer", "minimum": 1 },
                "lineCount": { "type": "integer", "minimum": 1 }
              },
              "required": ["path"],
              "additionalProperties": false
            }
            """,
        OutputSchemaJson = """
            {
              "type": "object",
              "properties": {
                "relativePath": { "type": "string" },
                "encoding": { "type": "string" },
                "sizeBytes": { "type": "integer" },
                "totalLines": { "type": "integer" },
                "startLine": { "type": "integer" },
                "returnedLines": { "type": "integer" },
                "content": { "type": "string" },
                "truncated": { "type": "boolean" }
              },
              "required": ["relativePath", "encoding", "sizeBytes", "totalLines",
                           "startLine", "returnedLines", "content", "truncated"]
            }
            """,
        RequiredPermission = AgentPermissionKind.FileSystemRead,
        IsWriteOperation = false,

        // O resultado é conteúdo de código do cliente: não vai para a auditoria.
        AuditPolicy = ToolAuditPolicy.ParametersOnly,
        Timeout = TimeSpan.FromSeconds(60)
    };

    protected override async Task<ToolResult> ExecuteCoreAsync(
        string parametersJson, ToolCallContext context, CancellationToken cancellationToken)
    {
        var parameters = ParseParameters<ReadFileParameters>(parametersJson);

        if (string.IsNullOrWhiteSpace(parameters.Path))
        {
            return ToolResult.Failed("O parâmetro 'path' é obrigatório.");
        }

        var resolved = Resolve(context, parameters.Path);
        var inspection = SourceFileGate.Inspect(resolved.FullPath);

        if (inspection.Rejection == FileRejectionReason.NotFound)
        {
            return ToolResult.NotFound(
                $"'{resolved.RelativePath}': {inspection.Message}");
        }

        if (inspection.Rejection is FileRejectionReason.OpaqueBinary
            or FileRejectionReason.BinaryContent)
        {
            // Recusa por natureza do arquivo, não por falta de permissão. Mesmo
            // status Denied, porque o modelo deve parar de tentar.
            return ToolResult.Denied($"'{resolved.RelativePath}': {inspection.Message}");
        }

        var startLine = Math.Max(1, parameters.StartLine ?? 1);
        var requestedCount = Math.Clamp(parameters.LineCount ?? MaxLinesPerCall, 1, MaxLinesPerCall);

        if (inspection.Rejection == FileRejectionReason.TooLarge && parameters.LineCount is null)
        {
            return ToolResult.Failed($"'{resolved.RelativePath}': {inspection.Message}");
        }

        var lines = new List<string>(Math.Min(requestedCount, 512));
        var totalLines = 0;

        using var reader = new StreamReader(
            resolved.FullPath,
            inspection.DetectedEncoding ?? System.Text.Encoding.UTF8,
            detectEncodingFromByteOrderMarks: false);

        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            totalLines++;

            if (totalLines >= startLine && lines.Count < requestedCount)
            {
                lines.Add(line);
            }
        }

        var truncated = totalLines > startLine - 1 + lines.Count;

        var result = new ReadFileResult(
            resolved.RelativePath,
            inspection.EncodingName ?? "utf-8",
            inspection.SizeBytes,
            totalLines,
            startLine,
            lines.Count,
            string.Join('\n', lines),
            truncated);

        return ToolResult.Success(Serialize(result), truncated);
    }
}

// --- search_content ------------------------------------------------------

public sealed class SearchContentParameters
{
    public string Pattern { get; set; } = string.Empty;

    public string? Path { get; set; }

    /// <summary>Extensões a considerar, por exemplo [".srw", ".sru"]. Vazio = todas de texto.</summary>
    public IReadOnlyList<string>? Extensions { get; set; }

    public bool IsRegex { get; set; }

    public bool CaseSensitive { get; set; }
}

public sealed record ContentMatch(string RelativePath, int LineNumber, string Line);

public sealed record SearchContentResult(
    string Pattern,
    string Path,
    int FilesScanned,
    int TotalMatches,
    IReadOnlyList<ContentMatch> Matches,
    bool Truncated);

/// <summary>
/// Procura conteúdo dentro dos arquivos de texto do workspace.
///
/// Expressões regulares usam o motor sem retrocesso (<c>NonBacktracking</c>): um
/// padrão vindo do modelo é entrada não confiável, e um padrão patológico com
/// retrocesso travaria o Worker consumindo CPU. Padrões que o motor sem
/// retrocesso não suporta são recusados com mensagem explícita, em vez de
/// executados em modo vulnerável.
/// </summary>
public sealed class SearchContentTool : FileSystemToolBase
{
    public const int MaxMatches = 300;
    public const int MaxFilesScanned = 5000;

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(5);

    public override ToolDescriptor Descriptor { get; } = new()
    {
        Name = "search_content",
        Description =
            "Procura texto dentro dos arquivos do workspace e devolve as linhas que casam, " +
            $"com o caminho e o número da linha. No máximo {MaxMatches} ocorrências. " +
            "Use isto antes de ler arquivos inteiros.",
        Category = "FileSystem",
        InputSchemaJson = """
            {
              "type": "object",
              "properties": {
                "pattern": { "type": "string" },
                "path": { "type": "string" },
                "extensions": { "type": "array", "items": { "type": "string" } },
                "isRegex": { "type": "boolean", "default": false },
                "caseSensitive": { "type": "boolean", "default": false }
              },
              "required": ["pattern"],
              "additionalProperties": false
            }
            """,
        OutputSchemaJson = """
            {
              "type": "object",
              "properties": {
                "pattern": { "type": "string" },
                "path": { "type": "string" },
                "filesScanned": { "type": "integer" },
                "totalMatches": { "type": "integer" },
                "matches": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "relativePath": { "type": "string" },
                      "lineNumber": { "type": "integer" },
                      "line": { "type": "string" }
                    },
                    "required": ["relativePath", "lineNumber", "line"]
                  }
                },
                "truncated": { "type": "boolean" }
              },
              "required": ["pattern", "path", "filesScanned", "totalMatches", "matches", "truncated"]
            }
            """,
        RequiredPermission = AgentPermissionKind.FileSystemSearch,
        IsWriteOperation = false,
        AuditPolicy = ToolAuditPolicy.ParametersOnly,
        Timeout = TimeSpan.FromSeconds(120)
    };

    protected override async Task<ToolResult> ExecuteCoreAsync(
        string parametersJson, ToolCallContext context, CancellationToken cancellationToken)
    {
        var parameters = ParseParameters<SearchContentParameters>(parametersJson);

        if (string.IsNullOrEmpty(parameters.Pattern))
        {
            return ToolResult.Failed("O parâmetro 'pattern' é obrigatório.");
        }

        var resolved = Resolve(context, parameters.Path);

        if (!Directory.Exists(resolved.FullPath))
        {
            return ToolResult.NotFound(
                $"O diretório '{resolved.RelativePath}' não existe no workspace.");
        }

        Regex regex;

        try
        {
            var options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

            if (!parameters.CaseSensitive)
            {
                options |= RegexOptions.IgnoreCase;
            }

            var pattern = parameters.IsRegex ? parameters.Pattern : Regex.Escape(parameters.Pattern);

            regex = new Regex(pattern, options, RegexTimeout);
        }
        // Padrão malformado lança ArgumentException; padrão que o motor sem
        // retrocesso não suporta lança NotSupportedException. Os dois precisam
        // virar mensagem útil: deixar escapar transformaria "seu padrão usa
        // retrovisor" em "a ferramenta falhou".
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return ToolResult.Failed(
                $"Padrão de busca inválido ou não suportado pelo motor sem retrocesso: {ex.Message} " +
                "Retrovisores e asserções de lookaround não são aceitos, porque um padrão " +
                "patológico travaria a execução. Reescreva o padrão sem esses recursos.");
        }

        var extensions = parameters.Extensions is { Count: > 0 }
            ? parameters.Extensions
                .Select(e => e.StartsWith('.') ? e : "." + e)
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;

        var options2 = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            MatchCasing = MatchCasing.CaseInsensitive,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
            IgnoreInaccessible = true
        };

        var matches = new List<ContentMatch>();
        var filesScanned = 0;
        var totalMatches = 0;

        foreach (var file in Directory.EnumerateFiles(resolved.FullPath, "*", options2))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (filesScanned >= MaxFilesScanned)
            {
                break;
            }

            if (extensions is not null && !extensions.Contains(Path.GetExtension(file)))
            {
                continue;
            }

            var inspection = SourceFileGate.Inspect(file);

            if (!inspection.IsReadableText)
            {
                continue;
            }

            filesScanned++;

            var relative = Path.GetRelativePath(context.WorkspaceRootPath, file);
            var lineNumber = 0;

            using var reader = new StreamReader(
                file, inspection.DetectedEncoding!, detectEncodingFromByteOrderMarks: false);

            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                lineNumber++;

                if (!regex.IsMatch(line))
                {
                    continue;
                }

                totalMatches++;

                if (matches.Count < MaxMatches)
                {
                    // A linha é recortada: uma linha de DataWindow pode ter
                    // milhares de caracteres, e o contexto útil está no começo.
                    matches.Add(new ContentMatch(
                        relative, lineNumber,
                        line.Length <= 400 ? line.TrimEnd() : line[..400].TrimEnd() + " […]"));
                }
            }
        }

        var truncated = totalMatches > matches.Count || filesScanned >= MaxFilesScanned;

        var result = new SearchContentResult(
            parameters.Pattern, resolved.RelativePath, filesScanned, totalMatches, matches, truncated);

        return ToolResult.Success(Serialize(result), truncated);
    }
}
