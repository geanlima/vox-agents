using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace VoxAgents.Tools.PowerBuilder;

/// <summary>Tipo de objeto PowerBuilder, derivado da extensão do fonte exportado.</summary>
public enum PowerBuilderObjectKind
{
    Unknown,
    Application,
    Window,
    DataWindow,
    UserObject,
    Function,
    Menu,
    Structure,
    Pipeline,
    Project,
    Target,
    Workspace
}

/// <summary>
/// Conhecimento sobre os formatos de arquivo do PowerBuilder.
///
/// As extensões vêm da especificação. A classificação de texto contra binário é
/// o que sustenta o ADR-007, e o formato de cabeçalho dos arquivos de
/// configuração foi verificado nos arquivos do Tutorial do PowerBuilder 22:
/// <c>Save Format v3.0(19990112)</c>, ASCII sem BOM.
/// </summary>
public static class PowerBuilderFileTypes
{
    private static readonly FrozenDictionary<string, PowerBuilderObjectKind> SourceExtensions =
        new Dictionary<string, PowerBuilderObjectKind>(StringComparer.OrdinalIgnoreCase)
        {
            [".sra"] = PowerBuilderObjectKind.Application,
            [".srw"] = PowerBuilderObjectKind.Window,
            [".srd"] = PowerBuilderObjectKind.DataWindow,
            [".sru"] = PowerBuilderObjectKind.UserObject,
            [".srf"] = PowerBuilderObjectKind.Function,
            [".srm"] = PowerBuilderObjectKind.Menu,
            [".srs"] = PowerBuilderObjectKind.Structure,
            [".srp"] = PowerBuilderObjectKind.Pipeline,
            [".srj"] = PowerBuilderObjectKind.Project,
            [".pbt"] = PowerBuilderObjectKind.Target,
            [".pbw"] = PowerBuilderObjectKind.Workspace
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>Extensões de fonte exportado, legíveis como texto.</summary>
    public static readonly FrozenSet<string> ExportedSourceExtensions =
        new[] { ".sra", ".srw", ".srd", ".sru", ".srf", ".srm", ".srs", ".srp", ".srj" }
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Binários. Nunca lidos como texto (ADR-007). Assinatura verificada de um
    /// PBL do PowerBuilder 22: <c>48 44 52 2A</c> ("HDR*").
    /// </summary>
    public static readonly FrozenSet<string> BinaryExtensions =
        new[] { ".pbl", ".pbd" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static PowerBuilderObjectKind KindFromExtension(string? extension) =>
        extension is not null && SourceExtensions.TryGetValue(extension, out var kind)
            ? kind
            : PowerBuilderObjectKind.Unknown;

    public static bool IsExportedSource(string path) =>
        ExportedSourceExtensions.Contains(Path.GetExtension(path));

    public static bool IsBinary(string path) =>
        BinaryExtensions.Contains(Path.GetExtension(path));
}

/// <summary>Função ou sub-rotina declarada em um objeto.</summary>
public sealed record PowerBuilderRoutine(
    string Name, string Scope, string? ReturnType, string Signature, int LineNumber);

/// <summary>Evento declarado ou implementado.</summary>
public sealed record PowerBuilderEvent(string Name, int LineNumber);

/// <summary>Controle contido em uma janela ou objeto de usuário.</summary>
public sealed record PowerBuilderControl(string Name, string TypeName, int LineNumber);

/// <summary>Tabela e colunas referenciadas por uma DataWindow.</summary>
public sealed record DataWindowSource(
    IReadOnlyList<string> Tables, IReadOnlyList<string> Columns, string? RetrieveStatement);

/// <summary>
/// Resultado da análise estática de um fonte exportado.
///
/// <see cref="Limitations"/> é parte do resultado, não um detalhe: análise textual
/// não resolve sobrecarga, polimorfismo em tempo de execução nem chamada dinâmica.
/// Omitir isso produziria análise de impacto falsamente confiante — o pior
/// resultado possível em sistema legado.
/// </summary>
public sealed record PowerBuilderObjectAnalysis
{
    public required string RelativePath { get; init; }

    public required PowerBuilderObjectKind Kind { get; init; }

    /// <summary>Nome do objeto, do cabeçalho de export ou da declaração global.</summary>
    public string? ObjectName { get; init; }

    /// <summary>Ancestral na herança. Nulo quando o objeto não herda.</summary>
    public string? Ancestor { get; init; }

    public string? ExportComment { get; init; }

    public required int TotalLines { get; init; }

    public required IReadOnlyList<PowerBuilderRoutine> Functions { get; init; }

    public required IReadOnlyList<PowerBuilderEvent> Events { get; init; }

    public required IReadOnlyList<PowerBuilderControl> Controls { get; init; }

    /// <summary>Nomes de outros objetos referenciados no corpo do fonte.</summary>
    public required IReadOnlyList<string> ReferencedObjects { get; init; }

    public DataWindowSource? DataWindow { get; init; }

    public required IReadOnlyList<string> Limitations { get; init; }
}

/// <summary>
/// Analisador estático de fontes PowerBuilder exportados.
///
/// Opera sobre texto, sem executar o PowerBuilder. Expressões regulares usam o
/// motor sem retrocesso onde possível e timeout em todos os casos: os padrões são
/// nossos, mas o <b>conteúdo</b> é de terceiros, e um fonte legado patológico não
/// deve travar o Worker.
/// </summary>
public static partial class PowerBuilderSourceParser
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [GeneratedRegex(@"^\$PBExportHeader\$(?<file>\S+)", RegexOptions.IgnoreCase, 5000)]
    private static partial Regex ExportHeader();

    [GeneratedRegex(@"^\$PBExportComments\$(?<comment>.*)$", RegexOptions.IgnoreCase, 5000)]
    private static partial Regex ExportComments();

    [GeneratedRegex(
        @"^\s*global\s+type\s+(?<name>[A-Za-z_][\w]*)\s+from\s+(?<ancestor>[A-Za-z_][\w]*)",
        RegexOptions.IgnoreCase, 5000)]
    private static partial Regex GlobalType();

    [GeneratedRegex(
        @"^\s*type\s+(?<name>[A-Za-z_][\w]*)\s+from\s+(?<type>[A-Za-z_][\w]*)\s+within\s+(?<parent>[A-Za-z_][\w]*)",
        RegexOptions.IgnoreCase, 5000)]
    private static partial Regex NestedType();

    [GeneratedRegex(
        @"^\s*(?<scope>public|private|protected)\s+(?<kind>function|subroutine)\s+(?<rest>.+)$",
        RegexOptions.IgnoreCase, 5000)]
    private static partial Regex RoutineDeclaration();

    [GeneratedRegex(@"^\s*event\s+(?:type\s+\S+\s+)?(?<name>[A-Za-z_][\w:]*)",
        RegexOptions.IgnoreCase, 5000)]
    private static partial Regex EventDeclaration();

    [GeneratedRegex(@"^\s*on\s+(?<object>[A-Za-z_][\w]*)\.(?<event>[A-Za-z_][\w]*)",
        RegexOptions.IgnoreCase, 5000)]
    private static partial Regex OnHandler();

    /// <summary>
    /// Candidatos a referência de objeto: identificadores com os prefixos de
    /// convenção do PowerBuilder. É heurística, e está declarada como tal em
    /// <see cref="PowerBuilderObjectAnalysis.Limitations"/>.
    /// </summary>
    [GeneratedRegex(@"\b(?<name>(?:w|dw|d|n_cst|n|u|m|s|f|uo|str)_[A-Za-z0-9_]{2,})\b",
        RegexOptions.IgnoreCase, 5000)]
    private static partial Regex ObjectReferenceCandidate();

    [GeneratedRegex(@"table\s*\(", RegexOptions.IgnoreCase, 5000)]
    private static partial Regex DataWindowTableBlock();

    [GeneratedRegex(@"name\s*=\s*(?<name>[A-Za-z_][\w\.]*)", RegexOptions.IgnoreCase, 5000)]
    private static partial Regex DataWindowColumnName();

    [GeneratedRegex(@"retrieve\s*=\s*""(?<sql>(?:[^""]|"""")*)""", RegexOptions.IgnoreCase, 5000)]
    private static partial Regex DataWindowRetrieve();

    /// <summary>Analisa um fonte já lido em memória.</summary>
    public static PowerBuilderObjectAnalysis Analyze(
        string relativePath, string content, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(content);

        var kind = PowerBuilderFileTypes.KindFromExtension(Path.GetExtension(relativePath));
        var lines = content.Split('\n');

        string? objectName = null;
        string? ancestor = null;
        string? exportComment = null;

        var functions = new List<PowerBuilderRoutine>();
        var events = new List<PowerBuilderEvent>();
        var controls = new List<PowerBuilderControl>();
        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < lines.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var line = lines[i].TrimEnd('\r');
            var lineNumber = i + 1;

            if (objectName is null && ExportHeader().Match(line) is { Success: true } header)
            {
                objectName = Path.GetFileNameWithoutExtension(header.Groups["file"].Value);
            }

            if (exportComment is null && ExportComments().Match(line) is { Success: true } comment)
            {
                var text = comment.Groups["comment"].Value.Trim();
                exportComment = text.Length == 0 ? null : text;
            }

            if (GlobalType().Match(line) is { Success: true } global)
            {
                objectName ??= global.Groups["name"].Value;
                ancestor ??= global.Groups["ancestor"].Value;
            }
            else if (NestedType().Match(line) is { Success: true } nested)
            {
                controls.Add(new PowerBuilderControl(
                    nested.Groups["name"].Value, nested.Groups["type"].Value, lineNumber));
            }

            if (RoutineDeclaration().Match(line) is { Success: true } routine)
            {
                var rest = routine.Groups["rest"].Value.Trim();
                var isFunction = routine.Groups["kind"].Value.Equals(
                    "function", StringComparison.OrdinalIgnoreCase);

                var (name, returnType) = ParseRoutineSignature(rest, isFunction);

                if (name is not null)
                {
                    functions.Add(new PowerBuilderRoutine(
                        name, routine.Groups["scope"].Value.ToLowerInvariant(),
                        returnType, rest, lineNumber));
                }
            }

            if (EventDeclaration().Match(line) is { Success: true } evt)
            {
                var name = evt.Groups["name"].Value;

                if (!events.Any(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    events.Add(new PowerBuilderEvent(name, lineNumber));
                }
            }
            else if (OnHandler().Match(line) is { Success: true } on)
            {
                var name = $"{on.Groups["object"].Value}.{on.Groups["event"].Value}";

                if (!events.Any(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    events.Add(new PowerBuilderEvent(name, lineNumber));
                }
            }

            foreach (var match in ObjectReferenceCandidate().Matches(line).Cast<Match>())
            {
                var candidate = match.Groups["name"].Value;

                if (!candidate.Equals(objectName, StringComparison.OrdinalIgnoreCase))
                {
                    references.Add(candidate);
                }
            }
        }

        var dataWindow = kind == PowerBuilderObjectKind.DataWindow
            ? ParseDataWindow(content, cancellationToken)
            : null;

        return new PowerBuilderObjectAnalysis
        {
            RelativePath = relativePath,
            Kind = kind,
            ObjectName = objectName,
            Ancestor = ancestor,
            ExportComment = exportComment,
            TotalLines = lines.Length,
            Functions = functions,
            Events = events,
            Controls = controls,
            ReferencedObjects = [.. references.OrderBy(r => r, StringComparer.OrdinalIgnoreCase)],
            DataWindow = dataWindow,
            Limitations = BuildLimitations(kind)
        };
    }

    private static (string? Name, string? ReturnType) ParseRoutineSignature(
        string rest, bool isFunction)
    {
        // function: "<tipo> <nome> (args)"; subroutine: "<nome> (args)".
        var parenthesis = rest.IndexOf('(', StringComparison.Ordinal);
        var head = (parenthesis >= 0 ? rest[..parenthesis] : rest).Trim();

        var parts = head.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (parts.Length == 0)
        {
            return (null, null);
        }

        return isFunction && parts.Length >= 2
            ? (parts[^1], string.Join(' ', parts[..^1]))
            : (parts[^1], null);
    }

    private static DataWindowSource ParseDataWindow(string content, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string? retrieve = null;

        if (DataWindowRetrieve().Match(content) is { Success: true } sql)
        {
            retrieve = sql.Groups["sql"].Value.Replace("\"\"", "\"", StringComparison.Ordinal).Trim();

            // Tabelas são extraídas do FROM do SELECT. Heurística declarada em
            // Limitations: um SELECT com subconsulta ou JOIN complexo não é
            // decomposto com confiança por expressão regular.
            foreach (var token in ExtractFromTables(retrieve))
            {
                tables.Add(token);
            }
        }

        if (DataWindowTableBlock().IsMatch(content))
        {
            foreach (var match in DataWindowColumnName().Matches(content).Cast<Match>())
            {
                var name = match.Groups["name"].Value;

                if (name.Contains('.', StringComparison.Ordinal))
                {
                    var table = name[..name.IndexOf('.', StringComparison.Ordinal)];
                    tables.Add(table);
                    columns.Add(name);
                }
                else
                {
                    columns.Add(name);
                }
            }
        }

        return new DataWindowSource(
            [.. tables.OrderBy(t => t, StringComparer.OrdinalIgnoreCase)],
            [.. columns.OrderBy(c => c, StringComparer.OrdinalIgnoreCase)],
            retrieve);
    }

    private static IEnumerable<string> ExtractFromTables(string sql)
    {
        var fromIndex = sql.IndexOf(" from ", StringComparison.OrdinalIgnoreCase);

        if (fromIndex < 0)
        {
            yield break;
        }

        var tail = sql[(fromIndex + 6)..];
        var stop = tail.IndexOf(" where ", StringComparison.OrdinalIgnoreCase);

        if (stop >= 0)
        {
            tail = tail[..stop];
        }

        foreach (var piece in tail.Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            var token = piece.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(token)
                && token.All(c => char.IsLetterOrDigit(c) || c is '_' or '.'))
            {
                yield return token;
            }
        }
    }

    private static List<string> BuildLimitations(PowerBuilderObjectKind kind)
    {
        var limitations = new List<string>
        {
            "Análise textual: não resolve sobrecarga de função, polimorfismo em tempo de execução " +
            "nem chamada dinâmica (TriggerEvent, PostEvent, Dynamic, CREATE USING).",

            "As referências a outros objetos são candidatas por convenção de nome " +
            "(prefixos w_, dw_, n_, u_, m_, s_, f_) e podem incluir falsos positivos " +
            "ou omitir objetos que não seguem a convenção."
        };

        if (kind == PowerBuilderObjectKind.DataWindow)
        {
            limitations.Add(
                "As tabelas da DataWindow são extraídas do SELECT por heurística: subconsulta, " +
                "JOIN complexo e SQL dinâmico não são decompostos com confiança.");
        }

        if (kind == PowerBuilderObjectKind.Unknown)
        {
            limitations.Add(
                "A extensão do arquivo não corresponde a um fonte PowerBuilder exportado conhecido.");
        }

        return limitations;
    }
}
