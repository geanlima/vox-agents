using System.Text.Json;
using VoxAgents.Application.Ai;

namespace VoxAgents.AgentEngine;

/// <summary>Mensagem guardada no checkpoint.</summary>
public sealed record CheckpointMessage(string Role, string Content);

/// <summary>
/// Estado serializado de uma execução, suficiente para retomá-la.
///
/// É isto que torna verdadeira a invariante "toda execução é retomável"
/// (ADR-005): o histórico da conversa com o modelo vive aqui, no banco, não na
/// memória do processo. Matar o Worker no meio de uma análise e reiniciá-lo
/// continua do último checkpoint — <b>sem repetir chamadas ao modelo já
/// concluídas</b>, que é o ponto que importa, porque cada uma foi paga.
///
/// O formato é opaco ao domínio de propósito: ele pertence ao motor, e versioná-lo
/// no domínio engessaria o motor. <see cref="Version"/> existe para que uma
/// mudança de formato possa ser detectada em vez de interpretada errado.
/// </summary>
public sealed record ExecutionCheckpoint
{
    /// <summary>Versão do formato. Incompatível significa recomeçar, não adivinhar.</summary>
    public int Version { get; init; } = 1;

    /// <summary>Identificador do envelope de conteúdo não confiável desta execução.</summary>
    public required string EnvelopeId { get; init; }

    public required List<CheckpointMessage> Messages { get; init; }

    public int ToolCallsMade { get; init; }

    public int FilesRead { get; init; }

    /// <summary>
    /// Assinatura da última chamada de ferramenta (nome + parâmetros).
    ///
    /// Usada para detecção de repetição: a mesma ferramenta com os mesmos
    /// parâmetros duas vezes seguidas, sem mudança de estado, é laço.
    /// </summary>
    public string? LastToolSignature { get; init; }

    /// <summary>Quantas vezes a assinatura atual se repetiu em sequência.</summary>
    public int RepeatedToolCalls { get; init; }

    private static readonly JsonSerializerOptions SerializerOptions =
        new(JsonSerializerDefaults.Web) { WriteIndented = false };

    public string Serialize() => JsonSerializer.Serialize(this, SerializerOptions);

    /// <summary>
    /// Desserializa um checkpoint. Devolve null quando não há nada para retomar
    /// ou quando o formato é de outra versão — casos em que recomeçar é correto e
    /// interpretar seria chute.
    /// </summary>
    public static ExecutionCheckpoint? TryDeserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var checkpoint = JsonSerializer.Deserialize<ExecutionCheckpoint>(json, SerializerOptions);

            return checkpoint is { Version: 1 } ? checkpoint : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Converte o histórico guardado em mensagens para o provedor.</summary>
    public List<AiMessage> ToAiMessages() =>
        [.. Messages.Select(m => new AiMessage(
            m.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase)
                ? AiRole.Assistant
                : AiRole.User,
            m.Content))];
}
