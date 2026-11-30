using System.Text.Json;
using System.Text.Json.Serialization;
using VoxAgents.Application.Agents;
using VoxAgents.Domain.Agents;

namespace VoxAgents.Infrastructure.Agents;

/// <summary>Modelo e limites declarados no arquivo de definição.</summary>
internal sealed record AgentModelDefinition
{
    public required string Provider { get; init; }

    public required string PrimaryModelId { get; init; }

    public string? FallbackModelId { get; init; }

    public string? ReasoningEffort { get; init; }

    public int? MaxOutputTokens { get; init; }

    public int? MaxContextTokens { get; init; }
}

internal sealed record AgentLimitsDefinition
{
    public int? MaxConcurrentAssignments { get; init; }

    public int? MaxIterationsPerExecution { get; init; }

    public int? MaxModelCallsPerDemand { get; init; }

    public long? MaxTokensPerDemand { get; init; }

    public decimal? MaxCostPerDemand { get; init; }

    public string CostCurrency { get; init; } = "USD";

    public int? ExecutionTimeoutMinutes { get; init; }

    public int? ToolTimeoutSeconds { get; init; }
}

internal sealed record AgentSkillDefinition
{
    public required string Name { get; init; }

    public required int ProficiencyLevel { get; init; }

    public string? Category { get; init; }
}

/// <summary>
/// Definição de um profissional virtual em arquivo.
///
/// ADR-020: um agente é configuração. Este é o formato dessa configuração, e
/// cadastrar Helena ou Victor será escrever outro arquivo destes — não compilar
/// uma classe nova.
/// </summary>
internal sealed record AgentDefinition
{
    public required string Name { get; init; }

    public required string ProfessionalName { get; init; }

    public required string Role { get; init; }

    public string? Department { get; init; }

    public required string Seniority { get; init; }

    public string Language { get; init; } = "pt-BR";

    public string? Description { get; init; }

    public string? Personality { get; init; }

    /// <summary>Arquivo com as instruções de sistema, relativo à pasta da definição.</summary>
    public required string InstructionsFile { get; init; }

    public required AgentModelDefinition Model { get; init; }

    public AgentLimitsDefinition Limits { get; init; } = new();

    public IReadOnlyList<AgentSkillDefinition> Skills { get; init; } = [];

    public IReadOnlyList<string> Permissions { get; init; } = [];

    /// <summary>Nota explicativa do arquivo. Ignorada na carga.</summary>
    [JsonPropertyName("permissionsNote")]
    public string? PermissionsNote { get; init; }
}

/// <summary>Definição de agente malformada ou ausente.</summary>
public sealed class AgentDefinitionException(string message) : Exception(message);

/// <summary>
/// Carrega a definição de um agente da pasta <c>agents/&lt;nome&gt;/</c>.
///
/// O nome vem da requisição e entra na composição de um caminho, então é validado
/// com rigor: apenas letras ASCII minúsculas, dígitos, <c>-</c> e <c>_</c>. Não é
/// paranoia — é o mesmo cuidado do path jail, no único outro lugar da plataforma
/// onde entrada externa toca um caminho de arquivo.
/// </summary>
public sealed class AgentDefinitionLoader(string definitionsRootPath)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>
    /// Lê a definição e devolve a requisição de cadastro correspondente.
    /// </summary>
    public async Task<CreateAgentRequest> LoadAsync(
        string agentName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentName);

        var name = agentName.Trim().ToLowerInvariant();

        if (!name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_'))
        {
            throw new AgentDefinitionException(
                $"Nome de agente inválido: '{agentName}'. " +
                "Aceita apenas letras ASCII minúsculas, dígitos, '-' e '_', porque o nome compõe " +
                "um caminho de diretório.");
        }

        var folder = Path.Combine(definitionsRootPath, name);
        var definitionPath = Path.Combine(folder, "definition.json");

        // Verificação de contenção, pelo mesmo motivo do path jail.
        var canonicalRoot = Path.GetFullPath(definitionsRootPath)
            .TrimEnd(Path.DirectorySeparatorChar);
        var canonicalDefinition = Path.GetFullPath(definitionPath);

        if (!canonicalDefinition.StartsWith(
                canonicalRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new AgentDefinitionException(
                $"O caminho da definição de '{agentName}' sai do diretório de definições.");
        }

        if (!File.Exists(canonicalDefinition))
        {
            throw new AgentDefinitionException(
                $"Definição não encontrada para o agente '{name}'. " +
                $"Esperado: agents/{name}/definition.json");
        }

        AgentDefinition definition;

        try
        {
            await using var stream = File.OpenRead(canonicalDefinition);

            definition = await JsonSerializer
                .DeserializeAsync<AgentDefinition>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new AgentDefinitionException(
                    $"A definição de '{name}' desserializou para nulo.");
        }
        catch (JsonException ex)
        {
            throw new AgentDefinitionException(
                $"A definição de '{name}' não é JSON válido: {ex.Message}");
        }

        var instructionsPath = Path.GetFullPath(
            Path.Combine(folder, definition.InstructionsFile));

        if (!instructionsPath.StartsWith(
                canonicalRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || !File.Exists(instructionsPath))
        {
            throw new AgentDefinitionException(
                $"Arquivo de instruções '{definition.InstructionsFile}' não encontrado ou fora " +
                $"do diretório de definições, para o agente '{name}'.");
        }

        var instructions = await File
            .ReadAllTextAsync(instructionsPath, cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(instructions))
        {
            throw new AgentDefinitionException(
                $"As instruções de '{name}' estão vazias. Sem instruções não há profissional.");
        }

        if (!Enum.TryParse<AgentSeniority>(definition.Seniority, ignoreCase: true, out var seniority))
        {
            throw new AgentDefinitionException(
                $"Senioridade '{definition.Seniority}' não reconhecida. " +
                $"Valores válidos: {string.Join(", ", Enum.GetNames<AgentSeniority>())}.");
        }

        if (!Enum.TryParse<AiProviderKind>(definition.Model.Provider, ignoreCase: true, out var provider))
        {
            throw new AgentDefinitionException(
                $"Provedor '{definition.Model.Provider}' não reconhecido. " +
                $"Valores válidos: {string.Join(", ", Enum.GetNames<AiProviderKind>())}.");
        }

        var permissions = new List<AgentPermissionKind>();

        foreach (var raw in definition.Permissions)
        {
            if (!Enum.TryParse<AgentPermissionKind>(raw, ignoreCase: true, out var permission))
            {
                throw new AgentDefinitionException(
                    $"Permissão '{raw}' não reconhecida na definição de '{name}'. " +
                    "Permissão com erro de digitação é permissão negada por acidente — ou, pior, " +
                    "concedida por acidente. Por isso a carga falha em vez de ignorar.");
            }

            permissions.Add(permission);
        }

        return new CreateAgentRequest(
            Name: definition.Name,
            ProfessionalName: definition.ProfessionalName,
            Role: definition.Role,
            Seniority: seniority,
            SystemInstructions: instructions,
            Provider: provider,
            PrimaryModelId: definition.Model.PrimaryModelId,
            FallbackModelId: definition.Model.FallbackModelId,
            ReasoningEffort: definition.Model.ReasoningEffort,
            MaxOutputTokens: definition.Model.MaxOutputTokens,
            MaxContextTokens: definition.Model.MaxContextTokens,
            Department: definition.Department,
            Description: definition.Description,
            Personality: definition.Personality,
            Language: definition.Language,
            MaxConcurrentAssignments: definition.Limits.MaxConcurrentAssignments,
            MaxIterationsPerExecution: definition.Limits.MaxIterationsPerExecution,
            MaxModelCallsPerDemand: definition.Limits.MaxModelCallsPerDemand,
            MaxTokensPerDemand: definition.Limits.MaxTokensPerDemand,
            MaxCostPerDemand: definition.Limits.MaxCostPerDemand,
            CostCurrency: definition.Limits.CostCurrency,
            Skills: [.. definition.Skills.Select(s =>
                new AgentSkillRequest(s.Name, s.ProficiencyLevel, s.Category))],
            Permissions: permissions);
    }
}
