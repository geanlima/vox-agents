using VoxAgents.Domain.Agents;

namespace VoxAgents.Application.Ai;

/// <summary>Papel de uma mensagem na conversa com o modelo.</summary>
public enum AiRole
{
    User,
    Assistant
}

/// <summary>
/// Uma mensagem. Tipo próprio, não o do SDK: é o que permite trocar de provedor
/// sem tocar no motor (ADR-004 / ADR-018).
/// </summary>
public sealed record AiMessage(AiRole Role, string Content);

/// <summary>
/// Schema JSON que a resposta deve obedecer.
///
/// O schema é enviado ao provedor para que ele imponha o formato na geração, e a
/// conformidade é verificada de novo na volta. Confiar só na imposição do
/// provedor deixaria a plataforma sem defesa quando o provedor mudar, falhar ou
/// for substituído por outro que não suporte o recurso.
/// </summary>
public sealed record AiJsonSchema(string Name, string SchemaJson);

/// <summary>Pedido de uma chamada ao modelo.</summary>
public sealed record AiRequest
{
    public required string ModelId { get; init; }

    public required string SystemInstructions { get; init; }

    public required IReadOnlyList<AiMessage> Messages { get; init; }

    public required int MaxOutputTokens { get; init; }

    /// <summary>
    /// Profundidade de raciocínio: "low", "medium", "high", "xhigh", "max".
    /// Texto, porque é um conceito que cada provedor nomeia do seu jeito.
    /// </summary>
    public string? ReasoningEffort { get; init; }

    /// <summary>Quando presente, a resposta é exigida em JSON conforme o schema.</summary>
    public AiJsonSchema? ResponseSchema { get; init; }
}

/// <summary>
/// Desfecho de uma chamada ao modelo.
///
/// <see cref="Refused"/> é distinto de <see cref="Failed"/> pelo mesmo motivo que
/// <c>Denied</c> é distinto de <c>Failed</c> nas ferramentas: recusa de
/// classificador de segurança do provedor não é defeito da plataforma, e insistir
/// não resolve.
/// </summary>
public enum AiCompletionStatus
{
    Succeeded,
    Refused,
    Truncated,
    Failed
}

/// <summary>
/// Consumo de tokens de uma chamada.
///
/// <see cref="CachedInputTokens"/> é separado porque é cobrado a uma fração do
/// preço de entrada: somá-lo aos tokens de entrada inflaria o custo calculado.
/// </summary>
public sealed record AiTokenUsage(
    long InputTokens,
    long OutputTokens,
    long CachedInputTokens,
    long CacheCreationInputTokens)
{
    public static AiTokenUsage Empty { get; } = new(0, 0, 0, 0);

    public long TotalTokens => InputTokens + OutputTokens + CachedInputTokens;
}

/// <summary>Resposta de uma chamada ao modelo.</summary>
public sealed record AiCompletion
{
    public required AiCompletionStatus Status { get; init; }

    /// <summary>Texto da resposta. Nulo quando o desfecho não é sucesso.</summary>
    public string? Text { get; init; }

    /// <summary>Modelo que efetivamente respondeu, que pode diferir do pedido.</summary>
    public required string ModelId { get; init; }

    public required AiTokenUsage Usage { get; init; }

    public required TimeSpan Duration { get; init; }

    /// <summary>Motivo de parada informado pelo provedor, como texto bruto.</summary>
    public string? StopReason { get; init; }

    /// <summary>Categoria da recusa, quando o provedor a informa.</summary>
    public string? RefusalCategory { get; init; }

    /// <summary>Descrição da falha. Nunca contém credencial nem URL de provedor.</summary>
    public string? FailureReason { get; init; }
}

/// <summary>
/// Porta de um provedor de inteligência artificial.
///
/// Nenhum tipo de SDK aparece nesta assinatura. É isso que o teste de arquitetura
/// verifica a cada build: se `Anthropic`, `OpenAI` ou `Microsoft.Extensions.AI`
/// aparecer entre as dependências de Application, o build de teste falha.
/// </summary>
public interface IAiProvider
{
    AiProviderKind Kind { get; }

    /// <summary>True se o provedor está configurado e pode ser chamado.</summary>
    bool IsConfigured { get; }

    Task<AiCompletion> CompleteAsync(AiRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Resolve o provedor de um agente.
///
/// Existe porque cada agente pode usar um provedor diferente (especificação,
/// item 4): Arthur em Claude, um classificador em modelo local. Sem o registro, a
/// escolha de provedor seria global.
/// </summary>
public interface IAiProviderRegistry
{
    /// <summary>Provedores registrados, configurados ou não.</summary>
    IReadOnlyCollection<AiProviderKind> RegisteredKinds { get; }

    bool TryResolve(AiProviderKind kind, out IAiProvider provider);

    /// <summary>Resolve ou lança, com mensagem que diz o que falta configurar.</summary>
    IAiProvider Resolve(AiProviderKind kind);
}

/// <summary>Provedor pedido não está registrado ou não está configurado.</summary>
public sealed class AiProviderUnavailableException(AiProviderKind kind, string reason)
    : Exception($"O provedor de IA '{kind}' não está disponível. {reason}")
{
    public AiProviderKind Kind { get; } = kind;
}
