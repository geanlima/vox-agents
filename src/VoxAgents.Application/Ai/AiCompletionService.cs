using System.Text.Json;
using VoxAgents.Application.Abstractions;
using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Auditing;
using VoxAgents.Domain.Costs;

namespace VoxAgents.Application.Ai;

/// <summary>Escrita do consumo de tokens. Separada da leitura, que é do gate.</summary>
public interface IAiUsageWriter
{
    void Add(TokenUsage usage);
}

/// <summary>Pedido de uma resposta estruturada e tipada.</summary>
/// <typeparam name="T">Tipo em que a resposta deve ser desserializada.</typeparam>
public sealed record AiStructuredRequest<T> where T : class
{
    public required Guid DemandId { get; init; }

    public required Guid AgentId { get; init; }

    /// <summary>Execução que originou a chamada. Correlaciona custo e passos.</summary>
    public required Guid ExecutionId { get; init; }

    public required AiProviderKind Provider { get; init; }

    public required string ModelId { get; init; }

    public required string SystemInstructions { get; init; }

    public required string Prompt { get; init; }

    public required int MaxOutputTokens { get; init; }

    public required AiJsonSchema Schema { get; init; }

    public string? ReasoningEffort { get; init; }

    /// <summary>
    /// Histórico da conversa anterior a <see cref="Prompt"/>.
    ///
    /// Existe para o motor de agentes, que retoma uma execução a partir do
    /// checkpoint: sem poder reenviar o histórico, a retomada teria de repetir as
    /// chamadas ao modelo já concluídas — que já foram pagas.
    /// </summary>
    public IReadOnlyList<AiMessage>? PriorMessages { get; init; }

    /// <summary>
    /// Validação de domínio sobre o objeto desserializado. Devolve a lista de
    /// problemas; lista vazia significa conforme.
    ///
    /// Existe porque schema JSON verifica forma, não sentido: ele garante que
    /// <c>affectedObjects[].file</c> é string, não que o arquivo exista.
    /// </summary>
    public Func<T, IReadOnlyList<string>>? Validate { get; init; }
}

/// <summary>Resultado de uma resposta estruturada.</summary>
public sealed record AiStructuredResult<T> where T : class
{
    public required bool Succeeded { get; init; }

    public T? Value { get; init; }

    /// <summary>Tentativas efetivamente feitas, cada uma cobrada.</summary>
    public required int Attempts { get; init; }

    public required AiTokenUsage TotalUsage { get; init; }

    public required decimal TotalCost { get; init; }

    public required string Currency { get; init; }

    /// <summary>Problemas da última tentativa, quando não houve sucesso.</summary>
    public required IReadOnlyList<string> ValidationErrors { get; init; }

    public AiCompletionStatus LastStatus { get; init; }

    public string? FailureReason { get; init; }
}

/// <summary>
/// Orquestra uma chamada ao modelo com resposta estruturada.
///
/// A ordem das etapas é a decisão central desta classe, e não é negociável:
///
/// <list type="number">
///   <item>gate de orçamento — <b>antes</b> de enviar qualquer coisa (ADR-013);</item>
///   <item>chamada ao provedor;</item>
///   <item>registro de consumo e custo, mesmo quando a resposta não serve;</item>
///   <item>verificação de conformidade;</item>
///   <item>nova tentativa, com os problemas realimentados, até o teto.</item>
/// </list>
///
/// O gate é consultado antes de <b>cada</b> tentativa, não só da primeira: uma
/// nova tentativa custa dinheiro igual.
/// </summary>
public sealed class AiCompletionService(
    IAiProviderRegistry providers,
    IAiBudgetGate budgetGate,
    IModelPricing pricing,
    IAiUsageWriter usageWriter,
    IAuditTrail auditTrail,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Tentativas totais: a primeira mais, no máximo, duas re-solicitações.
    /// Na terceira falha, a execução falha de forma explícita — nunca devolve
    /// um objeto parcial nem um valor inventado.
    /// </summary>
    public const int MaxAttempts = 3;

    private static readonly JsonSerializerOptions DeserializationOptions = new()
    {
        PropertyNameCaseInsensitive = true,

        // Campo não previsto no schema é tratado como não conformidade, não
        // ignorado em silêncio: um campo a mais costuma significar que o modelo
        // respondeu outra coisa.
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        AllowTrailingCommas = false
    };

    public async Task<AiStructuredResult<T>> CompleteAsync<T>(
        AiStructuredRequest<T> request,
        CancellationToken cancellationToken = default) where T : class
    {
        ArgumentNullException.ThrowIfNull(request);

        var provider = providers.Resolve(request.Provider);

        var messages = new List<AiMessage>(request.PriorMessages ?? [])
        {
            new(AiRole.User, request.Prompt)
        };

        var totalUsage = AiTokenUsage.Empty;
        var totalCost = 0m;
        IReadOnlyList<string> problems = [];
        var lastStatus = AiCompletionStatus.Failed;
        string? failureReason = null;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var estimatedInput = EstimateInputTokens(request.SystemInstructions, messages);

            var decision = await budgetGate.EvaluateAsync(new BudgetEvaluation
            {
                DemandId = request.DemandId,
                AgentId = request.AgentId,
                Provider = request.Provider,
                ModelId = request.ModelId,
                EstimatedInputTokens = estimatedInput,
                MaxOutputTokens = request.MaxOutputTokens
            }, cancellationToken).ConfigureAwait(false);

            if (!decision.Allowed)
            {
                await auditTrail.RecordAsync(AuditLog.Create(
                    timeProvider.GetUtcNow(), AuditCategory.Cost, "ModelCallBlockedByBudget",
                    AuditOutcome.Denied, AuditActorType.Agent, request.AgentId.ToString(),
                    subjectType: "Demand", subjectId: request.DemandId.ToString(),
                    detail: $"Tentativa {attempt} bloqueada. Limite: {decision.ExceededLimit}. " +
                            $"{decision.DenialReason}",
                    correlationId: request.ExecutionId.ToString("N")),
                    cancellationToken).ConfigureAwait(false);

                // Bloqueio de orçamento não é falha de resposta: é parada
                // deliberada, e o chamador precisa distinguir as duas.
                throw new AiBudgetExceededException(decision);
            }

            var completion = await provider.CompleteAsync(new AiRequest
            {
                ModelId = request.ModelId,
                SystemInstructions = request.SystemInstructions,
                Messages = messages,
                MaxOutputTokens = request.MaxOutputTokens,
                ReasoningEffort = request.ReasoningEffort,
                ResponseSchema = request.Schema
            }, cancellationToken).ConfigureAwait(false);

            lastStatus = completion.Status;

            // O consumo é registrado mesmo quando a resposta não serve: tentativa
            // malsucedida também foi cobrada, e esconder isso falsearia o custo.
            var cost = RecordUsage(request, completion, attempt);
            totalCost += cost;
            totalUsage = Accumulate(totalUsage, completion.Usage);

            if (completion.Status != AiCompletionStatus.Succeeded)
            {
                failureReason = completion.Status switch
                {
                    AiCompletionStatus.Refused =>
                        $"O provedor recusou a requisição (categoria: {completion.RefusalCategory ?? "não informada"}). " +
                        "Insistir não resolve: revise o conteúdo enviado.",
                    AiCompletionStatus.Truncated =>
                        $"A resposta foi truncada pelo limite de {request.MaxOutputTokens} tokens de saída.",
                    _ => completion.FailureReason ?? "Falha na chamada ao provedor."
                };

                // Recusa não se resolve repetindo. Truncamento e falha, sim.
                if (completion.Status == AiCompletionStatus.Refused)
                {
                    break;
                }

                problems = [failureReason];

                if (attempt == MaxAttempts)
                {
                    break;
                }

                messages.Add(new AiMessage(AiRole.User, BuildRetryPrompt(problems)));
                continue;
            }

            var (value, deserializationProblems) = TryDeserialize<T>(completion.Text);

            if (value is null)
            {
                problems = deserializationProblems;
            }
            else
            {
                var domainProblems = request.Validate?.Invoke(value) ?? [];

                if (domainProblems.Count == 0)
                {
                    await auditTrail.RecordAsync(AuditLog.Create(
                        timeProvider.GetUtcNow(), AuditCategory.Cost, "ModelCallSucceeded",
                        AuditOutcome.Succeeded, AuditActorType.Agent, request.AgentId.ToString(),
                        subjectType: "Demand", subjectId: request.DemandId.ToString(),
                        detail: $"Resposta conforme na tentativa {attempt}. " +
                                $"Modelo: {completion.ModelId}. " +
                                $"Tokens: {totalUsage.InputTokens} entrada, {totalUsage.OutputTokens} saída, " +
                                $"{totalUsage.CachedInputTokens} de cache. " +
                                $"Custo: {totalCost:F6} {pricing.Currency}.",
                        correlationId: request.ExecutionId.ToString("N")),
                        cancellationToken).ConfigureAwait(false);

                    return new AiStructuredResult<T>
                    {
                        Succeeded = true,
                        Value = value,
                        Attempts = attempt,
                        TotalUsage = totalUsage,
                        TotalCost = totalCost,
                        Currency = pricing.Currency,
                        ValidationErrors = [],
                        LastStatus = completion.Status
                    };
                }

                problems = domainProblems;
            }

            if (attempt == MaxAttempts)
            {
                break;
            }

            // Realimenta os problemas para que a nova tentativa tenha chance de
            // acertar. Repetir o mesmo pedido raramente produz resposta diferente.
            messages.Add(new AiMessage(AiRole.Assistant, completion.Text ?? string.Empty));
            messages.Add(new AiMessage(AiRole.User, BuildRetryPrompt(problems)));
        }

        failureReason ??=
            $"A resposta não ficou conforme ao schema '{request.Schema.Name}' em {MaxAttempts} tentativas.";

        await auditTrail.RecordAsync(AuditLog.Create(
            timeProvider.GetUtcNow(), AuditCategory.Agent, "ModelCallFailed",
            AuditOutcome.Failed, AuditActorType.Agent, request.AgentId.ToString(),
            subjectType: "Demand", subjectId: request.DemandId.ToString(),
            detail: $"{failureReason} Problemas: {string.Join(" | ", problems)}",
            correlationId: request.ExecutionId.ToString("N")),
            cancellationToken).ConfigureAwait(false);

        return new AiStructuredResult<T>
        {
            Succeeded = false,
            Value = null,
            Attempts = Math.Min(MaxAttempts, Math.Max(1, problems.Count)),
            TotalUsage = totalUsage,
            TotalCost = totalCost,
            Currency = pricing.Currency,
            ValidationErrors = problems,
            LastStatus = lastStatus,
            FailureReason = failureReason
        };
    }

    private decimal RecordUsage<T>(AiStructuredRequest<T> request, AiCompletion completion, int attempt)
        where T : class
    {
        _ = attempt;

        var cost = pricing.TryGetPrice(request.Provider, completion.ModelId, out var price)
            ? price.Calculate(completion.Usage)
            : 0m;

        usageWriter.Add(TokenUsage.Create(
            request.ExecutionId,
            request.DemandId,
            request.AgentId,
            request.Provider,
            completion.ModelId,
            completion.Usage.InputTokens,
            completion.Usage.OutputTokens,
            cost,
            timeProvider.GetUtcNow(),
            (int)Math.Min(int.MaxValue, completion.Duration.TotalMilliseconds),
            completion.Usage.CachedInputTokens,
            pricing.Currency,
            pricing.Version));

        return cost;
    }

    private static AiTokenUsage Accumulate(AiTokenUsage total, AiTokenUsage increment) => new(
        total.InputTokens + increment.InputTokens,
        total.OutputTokens + increment.OutputTokens,
        total.CachedInputTokens + increment.CachedInputTokens,
        total.CacheCreationInputTokens + increment.CacheCreationInputTokens);

    private static (T? Value, IReadOnlyList<string> Problems) TryDeserialize<T>(string? text)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return (null, ["A resposta veio vazia."]);
        }

        // Deliberadamente não se procura um objeto JSON dentro de texto em prosa.
        // Garimpar JSON de uma resposta mal formada esconde um provedor que parou
        // de respeitar o formato pedido, e o erro só aparece muito depois.
        try
        {
            var value = JsonSerializer.Deserialize<T>(text, DeserializationOptions);

            return value is null
                ? (null, ["A resposta desserializou para nulo."])
                : (value, []);
        }
        catch (JsonException ex)
        {
            return (null, [$"A resposta não é JSON conforme: {ex.Message}"]);
        }
    }

    private static string BuildRetryPrompt(IReadOnlyList<string> problems) =>
        $"""
        A resposta anterior não foi aceita. Problemas encontrados:

        {string.Join(Environment.NewLine, problems.Select(p => $"- {p}"))}

        Responda novamente, apenas com o JSON pedido, corrigindo exatamente esses pontos.
        Não acrescente texto antes nem depois do JSON.
        """;

    /// <summary>
    /// Estimativa grosseira de tokens de entrada, para o gate de orçamento.
    ///
    /// Quatro caracteres por token é aproximação conhecida e suficiente aqui: o
    /// gate precisa saber se a chamada <i>cabe</i>, não quanto exatamente vai
    /// custar. O consumo real vem do provedor depois e é o que fica registrado.
    /// Contagem exata exigiria uma chamada extra ao endpoint de contagem, que
    /// também custa.
    /// </summary>
    private static long EstimateInputTokens(string systemInstructions, IReadOnlyList<AiMessage> messages)
    {
        var characters = systemInstructions.Length + messages.Sum(m => m.Content.Length);
        return characters / 4;
    }
}
