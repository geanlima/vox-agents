namespace VoxAgents.Domain.Agents;

/// <summary>
/// Provedor e modelos de um agente.
///
/// Separada de <see cref="AgentConfiguration"/> porque muda por outro motivo:
/// trocar de modelo é decisão de custo e capacidade, e acontece com muito mais
/// frequência que reescrever instruções.
///
/// O identificador do modelo é texto livre, não enum, de propósito: provedores
/// lançam modelos novos sem pedir licença, e um enum obrigaria a recompilar a
/// plataforma para usar um modelo que já existe.
/// </summary>
public sealed class AgentModelConfiguration
{
    public const int ModelIdMaxLength = 120;

    private AgentModelConfiguration()
    {
        // Construtor para materialização pelo EF Core.
    }

    public Guid Id { get; private set; }

    public Guid AgentId { get; private set; }

    public AiProviderKind Provider { get; private set; }

    /// <summary>Modelo principal, por exemplo "claude-opus-5-5".</summary>
    public string PrimaryModelId { get; private set; } = string.Empty;

    /// <summary>
    /// Modelo alternativo, usado quando o principal falha ou está indisponível.
    /// Opcional.
    /// </summary>
    public string? FallbackModelId { get; private set; }

    /// <summary>
    /// Profundidade de raciocínio pedida ao modelo, quando o provedor suportar
    /// ("low", "medium", "high", "xhigh", "max"). Texto pelo mesmo motivo do
    /// identificador do modelo.
    /// </summary>
    public string? ReasoningEffort { get; private set; }

    /// <summary>Teto de tokens de saída por chamada.</summary>
    public int MaxOutputTokens { get; private set; } = 16_000;

    /// <summary>
    /// Limite de contexto considerado pela plataforma ao montar o prompt. Pode ser
    /// menor que o do modelo, para conter custo.
    /// </summary>
    public int? MaxContextTokens { get; private set; }

    public static AgentModelConfiguration Create(
        AiProviderKind provider,
        string primaryModelId,
        string? fallbackModelId = null,
        string? reasoningEffort = null,
        int? maxOutputTokens = null,
        int? maxContextTokens = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(primaryModelId);

        if (primaryModelId.Length > ModelIdMaxLength)
        {
            throw new ArgumentException(
                $"PrimaryModelId excede {ModelIdMaxLength} caracteres.", nameof(primaryModelId));
        }

        if (fallbackModelId is { Length: > ModelIdMaxLength })
        {
            throw new ArgumentException(
                $"FallbackModelId excede {ModelIdMaxLength} caracteres.", nameof(fallbackModelId));
        }

        if (maxOutputTokens is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxOutputTokens), "Deve ser maior que zero.");
        }

        if (maxContextTokens is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxContextTokens), "Deve ser maior que zero.");
        }

        return new AgentModelConfiguration
        {
            Id = Guid.CreateVersion7(),
            Provider = provider,
            PrimaryModelId = primaryModelId.Trim(),
            FallbackModelId = string.IsNullOrWhiteSpace(fallbackModelId) ? null : fallbackModelId.Trim(),
            ReasoningEffort = string.IsNullOrWhiteSpace(reasoningEffort) ? null : reasoningEffort.Trim(),
            MaxOutputTokens = maxOutputTokens ?? 16_000,
            MaxContextTokens = maxContextTokens
        };
    }

    public void ChangeModel(string primaryModelId, string? fallbackModelId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(primaryModelId);

        PrimaryModelId = primaryModelId.Trim();
        FallbackModelId = string.IsNullOrWhiteSpace(fallbackModelId) ? null : fallbackModelId.Trim();
    }
}
