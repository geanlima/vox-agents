using System.Text.Json;
using System.Text.Json.Serialization;
using VoxAgents.Application.Tools;
using VoxAgents.Domain.Agents;
using VoxAgents.Tools.FileSystem;

namespace VoxAgents.Tools.PowerBuilder;

public sealed class AnalyzeObjectParameters
{
    public string Path { get; set; } = string.Empty;
}

/// <summary>
/// Analisa um fonte PowerBuilder exportado: objeto, herança, funções, eventos,
/// controles, referências e, em DataWindow, tabelas e colunas.
///
/// Recusa binário com a mesma mensagem do <c>read_file</c>: um PBL não é
/// analisável como texto, e dizer isso com clareza é melhor que devolver um
/// resultado vazio que o modelo interpretaria como "objeto sem funções".
/// </summary>
public sealed class AnalyzePowerBuilderObjectTool : IAgentTool
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public ToolDescriptor Descriptor { get; } = new()
    {
        Name = "analyze_powerbuilder_object",
        Description =
            "Analisa um fonte PowerBuilder exportado (.srw, .srd, .sru, .srf, .srm, .srs, .sra, .srp) " +
            "e devolve o objeto, o ancestral na herança, funções, eventos, controles e as referências " +
            "a outros objetos. Em DataWindow, devolve também tabelas, colunas e o SELECT. " +
            "O resultado inclui as limitações da análise textual, que devem ser repassadas nas premissas " +
            "de qualquer estimativa. Bibliotecas (.pbl, .pbd) são recusadas: exigem exportação prévia.",
        Category = "PowerBuilder",
        InputSchemaJson = """
            {
              "type": "object",
              "properties": {
                "path": { "type": "string", "description": "Caminho relativo à raiz do workspace." }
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
                "kind": { "type": "string" },
                "objectName": { "type": ["string", "null"] },
                "ancestor": { "type": ["string", "null"] },
                "exportComment": { "type": ["string", "null"] },
                "totalLines": { "type": "integer" },
                "functions": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "name": { "type": "string" },
                      "scope": { "type": "string" },
                      "returnType": { "type": ["string", "null"] },
                      "signature": { "type": "string" },
                      "lineNumber": { "type": "integer" }
                    },
                    "required": ["name", "scope", "signature", "lineNumber"]
                  }
                },
                "events": { "type": "array", "items": { "type": "object" } },
                "controls": { "type": "array", "items": { "type": "object" } },
                "referencedObjects": { "type": "array", "items": { "type": "string" } },
                "dataWindow": { "type": ["object", "null"] },
                "limitations": { "type": "array", "items": { "type": "string" } }
              },
              "required": ["relativePath", "kind", "totalLines", "functions", "events",
                           "controls", "referencedObjects", "limitations"]
            }
            """,
        RequiredPermission = AgentPermissionKind.PowerBuilderAnalyze,
        IsWriteOperation = false,

        // O resultado cita nomes de objetos do cliente, mas não o conteúdo do
        // código: um recorte é útil na auditoria e não vaza o fonte.
        AuditPolicy = ToolAuditPolicy.ParametersAndResultPreview,
        Timeout = TimeSpan.FromSeconds(60)
    };

    public async Task<ToolResult> ExecuteAsync(
        string parametersJson,
        ToolCallContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var parameters = string.IsNullOrWhiteSpace(parametersJson)
                ? new AnalyzeObjectParameters()
                : JsonSerializer.Deserialize<AnalyzeObjectParameters>(parametersJson, JsonOptions)
                  ?? new AnalyzeObjectParameters();

            if (string.IsNullOrWhiteSpace(parameters.Path))
            {
                return ToolResult.Failed("O parâmetro 'path' é obrigatório.");
            }

            var resolved = WorkspacePathJail.Resolve(context.WorkspaceRootPath, parameters.Path);
            var inspection = SourceFileGate.Inspect(resolved.FullPath);

            if (inspection.Rejection == FileRejectionReason.NotFound)
            {
                return ToolResult.NotFound($"'{resolved.RelativePath}': {inspection.Message}");
            }

            if (!inspection.IsReadableText)
            {
                return ToolResult.Denied($"'{resolved.RelativePath}': {inspection.Message}");
            }

            var content = await File
                .ReadAllTextAsync(resolved.FullPath, inspection.DetectedEncoding!, cancellationToken)
                .ConfigureAwait(false);

            var analysis = PowerBuilderSourceParser.Analyze(
                resolved.RelativePath, content, cancellationToken);

            return ToolResult.Success(JsonSerializer.Serialize(analysis, JsonOptions));
        }
        catch (PathJailViolationException ex)
        {
            return ToolResult.Denied(ex.Message);
        }
        catch (JsonException ex)
        {
            return ToolResult.Failed($"Parâmetros inválidos: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ToolResult.Failed($"Falha de acesso ao arquivo ({ex.GetType().Name}).");
        }
    }
}

public sealed class ListObjectsParameters
{
    public string? Path { get; set; }

    /// <summary>Filtra por tipo de objeto, por exemplo "Window" ou "DataWindow".</summary>
    public string? Kind { get; set; }
}

public sealed record PowerBuilderObjectSummary(
    string RelativePath, string Kind, string ObjectName, long SizeBytes);

public sealed record ListObjectsResult(
    string Path,
    int TotalObjects,
    int BinariesSkipped,
    IReadOnlyList<PowerBuilderObjectSummary> Objects,
    bool Truncated,
    IReadOnlyList<string> Notes);

/// <summary>
/// Inventaria os objetos PowerBuilder de um workspace a partir dos fontes
/// exportados.
///
/// Conta e relata os binários encontrados em vez de ignorá-los em silêncio: um
/// workspace com 300 PBLs e nenhum fonte exportado precisa dizer isso em voz
/// alta, ou o agente concluiria que o projeto está vazio.
/// </summary>
public sealed class ListPowerBuilderObjectsTool : IAgentTool
{
    public const int MaxObjects = 2000;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public ToolDescriptor Descriptor { get; } = new()
    {
        Name = "list_powerbuilder_objects",
        Description =
            "Inventaria os objetos PowerBuilder do workspace a partir dos fontes exportados, " +
            "com tipo e caminho. Relata separadamente quantas bibliotecas binárias (.pbl, .pbd) " +
            "foram encontradas: elas exigem exportação por ferramenta oficial antes de poderem " +
            "ser analisadas. Use isto primeiro, para saber o que existe.",
        Category = "PowerBuilder",
        InputSchemaJson = """
            {
              "type": "object",
              "properties": {
                "path": { "type": "string" },
                "kind": { "type": "string", "description": "Window, DataWindow, UserObject, ..." }
              },
              "additionalProperties": false
            }
            """,
        OutputSchemaJson = """
            {
              "type": "object",
              "properties": {
                "path": { "type": "string" },
                "totalObjects": { "type": "integer" },
                "binariesSkipped": { "type": "integer" },
                "objects": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "relativePath": { "type": "string" },
                      "kind": { "type": "string" },
                      "objectName": { "type": "string" },
                      "sizeBytes": { "type": "integer" }
                    },
                    "required": ["relativePath", "kind", "objectName", "sizeBytes"]
                  }
                },
                "truncated": { "type": "boolean" },
                "notes": { "type": "array", "items": { "type": "string" } }
              },
              "required": ["path", "totalObjects", "binariesSkipped", "objects", "truncated", "notes"]
            }
            """,
        RequiredPermission = AgentPermissionKind.PowerBuilderAnalyze,
        IsWriteOperation = false,
        Timeout = TimeSpan.FromSeconds(120)
    };

    public Task<ToolResult> ExecuteAsync(
        string parametersJson,
        ToolCallContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var parameters = string.IsNullOrWhiteSpace(parametersJson)
                ? new ListObjectsParameters()
                : JsonSerializer.Deserialize<ListObjectsParameters>(parametersJson, JsonOptions)
                  ?? new ListObjectsParameters();

            var resolved = WorkspacePathJail.Resolve(context.WorkspaceRootPath, parameters.Path);

            if (!Directory.Exists(resolved.FullPath))
            {
                return Task.FromResult(ToolResult.NotFound(
                    $"O diretório '{resolved.RelativePath}' não existe no workspace."));
            }

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MatchCasing = MatchCasing.CaseInsensitive,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
                IgnoreInaccessible = true
            };

            var objects = new List<PowerBuilderObjectSummary>();
            var binaries = 0;
            var total = 0;

            foreach (var file in Directory.EnumerateFiles(resolved.FullPath, "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (PowerBuilderFileTypes.IsBinary(file))
                {
                    binaries++;
                    continue;
                }

                if (!PowerBuilderFileTypes.IsExportedSource(file))
                {
                    continue;
                }

                var kind = PowerBuilderFileTypes.KindFromExtension(Path.GetExtension(file));

                if (!string.IsNullOrWhiteSpace(parameters.Kind)
                    && !kind.ToString().Equals(parameters.Kind.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                total++;

                if (objects.Count >= MaxObjects)
                {
                    continue;
                }

                objects.Add(new PowerBuilderObjectSummary(
                    Path.GetRelativePath(context.WorkspaceRootPath, file),
                    kind.ToString(),
                    Path.GetFileNameWithoutExtension(file),
                    new FileInfo(file).Length));
            }

            var notes = new List<string>();

            if (binaries > 0)
            {
                notes.Add(
                    $"{binaries} biblioteca(s) binária(s) (.pbl/.pbd) encontrada(s) e não analisada(s). " +
                    "Objetos dentro delas exigem exportação por ferramenta oficial compatível com a " +
                    "versão instalada do PowerBuilder antes de poderem ser lidos.");
            }

            if (total == 0 && binaries > 0)
            {
                notes.Add(
                    "Nenhum fonte exportado foi encontrado, apenas binários. O projeto NÃO está vazio: " +
                    "o código está dentro das bibliotecas e precisa ser exportado primeiro.");
            }

            var result = new ListObjectsResult(
                resolved.RelativePath, total, binaries,
                [.. objects.OrderBy(o => o.Kind, StringComparer.Ordinal)
                           .ThenBy(o => o.ObjectName, StringComparer.OrdinalIgnoreCase)],
                total > objects.Count,
                notes);

            return Task.FromResult(ToolResult.Success(
                JsonSerializer.Serialize(result, JsonOptions), total > objects.Count));
        }
        catch (PathJailViolationException ex)
        {
            return Task.FromResult(ToolResult.Denied(ex.Message));
        }
        catch (JsonException ex)
        {
            return Task.FromResult(ToolResult.Failed($"Parâmetros inválidos: {ex.Message}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(ToolResult.Failed(
                $"Falha de acesso ao sistema de arquivos ({ex.GetType().Name})."));
        }
    }
}
