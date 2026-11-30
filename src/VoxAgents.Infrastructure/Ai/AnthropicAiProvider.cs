using System.Diagnostics;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VoxAgents.Application.Ai;
using VoxAgents.Domain.Agents;

namespace VoxAgents.Infrastructure.Ai;

/// <summary>
/// Adaptador do SDK oficial da Anthropic.
///
/// É o único arquivo da plataforma que conhece tipos do SDK. Trocar de provedor,
/// ou absorver uma mudança de API da Anthropic, altera aqui e em nenhum outro
/// lugar (ADR-004 / ADR-018).
///
/// Decisão sobre `thinking`: no Claude Opus 5.5 o raciocínio é sempre ativo e
/// configurá-lo explicitamente retorna 400. A profundidade é controlada por
/// <c>OutputConfig.Effort</c>, cujo padrão nesse modelo é `medium` — por isso o
/// efeito é definido explicitamente quando o agente o informa.
///
/// <b>Fallback de recusa não é usado nesta fase.</b> O parâmetro `fallbacks` do
/// servidor existe apenas no endpoint beta (`client.Beta.Messages`), e
/// `MessageCreateParams` do endpoint estável não tem `Fallbacks` nem `Betas` —
/// verificado na documentação do pacote 13.14.0. Em vez de inventar a chamada, a
/// recusa é detectada e devolvida como <see cref="AiCompletionStatus.Refused"/>,
/// que o motor trata como parada deliberada. Reavaliar quando o endpoint estável
/// expuser o parâmetro.
/// </summary>
internal sealed partial class AnthropicAiProvider : IAiProvider, IDisposable
{
    private readonly AnthropicOptions _options;
    private readonly ILogger<AnthropicAiProvider> _logger;
    private readonly AnthropicClient? _client;

    public AnthropicAiProvider(
        IOptions<AnthropicOptions> options,
        ILogger<AnthropicAiProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options.Value;
        _logger = logger;

        if (_options.IsConfigured)
        {
            _client = new AnthropicClient
            {
                ApiKey = _options.ApiKey,
                Timeout = _options.Timeout,
                MaxRetries = _options.MaxRetries
            };
        }
    }

    public AiProviderKind Kind => AiProviderKind.Anthropic;

    public bool IsConfigured => _client is not null;

    public async Task<AiCompletion> CompleteAsync(
        AiRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_client is null)
        {
            throw new AiProviderUnavailableException(
                Kind,
                $"Chave de API não configurada. Em desenvolvimento: " +
                $"dotnet user-secrets set \"{AnthropicOptions.SectionName}:ApiKey\" \"<sua chave>\" " +
                "--project src/VoxAgents.Api");
        }

        var modelId = string.IsNullOrWhiteSpace(request.ModelId)
            ? _options.DefaultModelId
            : request.ModelId;

        // As propriedades do SDK são `init`-only: o objeto é construído de uma vez,
        // não montado por atribuições.
        var parameters = new MessageCreateParams
        {
            Model = modelId,
            MaxTokens = request.MaxOutputTokens,
            System = request.SystemInstructions,
            Messages = [.. request.Messages.Select(ToSdkMessage)],
            OutputConfig = BuildOutputConfig(request)
        };

        var stopwatch = Stopwatch.StartNew();

        try
        {
            var message = await _client.Messages
                .Create(parameters, cancellationToken)
                .ConfigureAwait(false);

            stopwatch.Stop();

            return Translate(message, modelId, stopwatch.Elapsed);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();

            // A mensagem da exceção pode conter URL, cabeçalho ou identificador de
            // requisição. O detalhe completo vai para o log; a resposta devolvida
            // ao motor carrega apenas o tipo da falha.
            LogProviderFailure(_logger, modelId, ex);

            return new AiCompletion
            {
                Status = AiCompletionStatus.Failed,
                ModelId = modelId,
                Usage = AiTokenUsage.Empty,
                Duration = stopwatch.Elapsed,
                FailureReason = $"Falha na chamada ao provedor Anthropic ({ex.GetType().Name}). " +
                                "Consulte os logs da aplicação."
            };
        }
    }

    private static MessageParam ToSdkMessage(AiMessage message) => message.Role switch
    {
        AiRole.Assistant => new AssistantMessageParam { Content = message.Content },
        _ => new UserMessageParam { Content = message.Content }
    };

    private static OutputConfig? BuildOutputConfig(AiRequest request)
    {
        var effort = ParseEffort(request.ReasoningEffort);
        var format = BuildJsonFormat(request.ResponseSchema);

        return effort is null && format is null
            ? null
            : new OutputConfig { Effort = effort, Format = format };
    }

    /// <summary>
    /// Converte o schema em `output_config.format`, que faz o provedor impor o
    /// formato durante a geração. A conformidade é verificada de novo na volta,
    /// pelo <c>AiCompletionService</c>.
    /// </summary>
    private static JsonOutputFormat? BuildJsonFormat(AiJsonSchema? schema)
    {
        if (schema is null)
        {
            return null;
        }

        var document = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(schema.SchemaJson)
                       ?? throw new InvalidOperationException(
                           $"O schema '{schema.Name}' não é um objeto JSON válido.");

        return new JsonOutputFormat { Schema = document };
    }

    private static Effort? ParseEffort(string? effort) =>
        string.IsNullOrWhiteSpace(effort)
            ? null
            : effort.Trim().ToLowerInvariant() switch
            {
                "low" => Effort.Low,
                "medium" => Effort.Medium,
                "high" => Effort.High,
                "xhigh" => Effort.Xhigh,
                "max" => Effort.Max,
                _ => null
            };

    private static AiCompletion Translate(Message message, string requestedModel, TimeSpan duration)
    {
        var usage = new AiTokenUsage(
            message.Usage.InputTokens,
            message.Usage.OutputTokens,
            message.Usage.CacheReadInputTokens ?? 0,
            message.Usage.CacheCreationInputTokens ?? 0);

        var stopReason = message.StopReason?.ToString();

        // Recusa de classificador vem com HTTP 200: sem verificar o motivo de
        // parada antes de ler o conteúdo, a plataforma trataria uma recusa como
        // resposta vazia e tentaria de novo, sem necessidade e com custo.
        if (string.Equals(stopReason, "refusal", StringComparison.OrdinalIgnoreCase))
        {
            return new AiCompletion
            {
                Status = AiCompletionStatus.Refused,
                ModelId = message.Model?.ToString() ?? requestedModel,
                Usage = usage,
                Duration = duration,
                StopReason = stopReason,
                RefusalCategory = message.StopDetails?.ToString()
            };
        }

        var text = ExtractText(message);

        if (string.Equals(stopReason, "max_tokens", StringComparison.OrdinalIgnoreCase))
        {
            return new AiCompletion
            {
                Status = AiCompletionStatus.Truncated,
                Text = text,
                ModelId = message.Model?.ToString() ?? requestedModel,
                Usage = usage,
                Duration = duration,
                StopReason = stopReason
            };
        }

        return new AiCompletion
        {
            Status = AiCompletionStatus.Succeeded,
            Text = text,
            ModelId = message.Model?.ToString() ?? requestedModel,
            Usage = usage,
            Duration = duration,
            StopReason = stopReason
        };
    }

    /// <summary>
    /// Concatena os blocos de texto da resposta.
    ///
    /// Blocos de raciocínio são ignorados de propósito: no Claude Opus 5.5 eles
    /// vêm vazios por padrão, e o conteúdo útil está nos blocos de texto.
    /// </summary>
    private static string ExtractText(Message message)
    {
        var parts = new List<string>();

        foreach (var block in message.Content)
        {
            if (block.TryPickText(out var textBlock) && !string.IsNullOrEmpty(textBlock.Text))
            {
                parts.Add(textBlock.Text);
            }
        }

        return string.Concat(parts);
    }

    [LoggerMessage(EventId = 3000, Level = LogLevel.Error,
        Message = "Falha na chamada ao provedor Anthropic. Modelo: {ModelId}.")]
    private static partial void LogProviderFailure(ILogger logger, string modelId, Exception exception);

    /// <summary>
    /// O cliente do SDK é descartável e mantém o <c>HttpClient</c> interno. Como
    /// este provedor é singleton, o descarte acontece no encerramento do contêiner.
    /// </summary>
    public void Dispose() => _client?.Dispose();
}
