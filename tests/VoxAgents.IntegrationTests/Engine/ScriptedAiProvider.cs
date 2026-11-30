using System.Text.Json;
using VoxAgents.AgentEngine;
using VoxAgents.Application.Ai;
using VoxAgents.Domain.Agents;

namespace VoxAgents.IntegrationTests.Engine;

/// <summary>
/// Provedor de IA roteirizado, para exercitar o motor sem rede e sem custo.
///
/// Guarda cada requisição recebida, o que permite verificar coisas que não se
/// veem de fora: que a retomada não repetiu chamadas, que o conteúdo de arquivo
/// chegou envelopado, que o histórico foi reenviado.
/// </summary>
internal sealed class ScriptedAiProvider : IAiProvider
{
    private readonly Queue<string> _responses = new();

    public AiProviderKind Kind => AiProviderKind.Anthropic;

    public bool IsConfigured => true;

    public List<AiRequest> Requests { get; } = [];

    public int CallCount => Requests.Count;

    /// <summary>Quando definido, a chamada de número N lança — simula queda do processo.</summary>
    public int? ThrowOnCall { get; set; }

    /// <summary>Executado antes de cada resposta. Permite mexer no banco no meio da execução.</summary>
    public Action<int>? BeforeResponse { get; set; }

    internal ScriptedAiProvider Decide(AgentActionKind kind, string? tool = null,
        object? parameters = null, string? reason = null, string reasoning = "Raciocínio de teste.")
    {
        var action = new Dictionary<string, object?>
        {
            ["kind"] = kind.ToString(),
            ["tool"] = tool,
            ["parameters"] = parameters is null ? null : JsonSerializer.Serialize(parameters),
            ["reason"] = reason
        };

        _responses.Enqueue(JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["reasoning"] = reasoning,
            ["action"] = action
        }));

        return this;
    }

    internal ScriptedAiProvider Analysis(object analysis)
    {
        _responses.Enqueue(JsonSerializer.Serialize(analysis));
        return this;
    }

    /// <summary>Enfileira uma resposta crua, para testar não conformidade.</summary>
    internal ScriptedAiProvider Raw(string json)
    {
        _responses.Enqueue(json);
        return this;
    }

    public Task<AiCompletion> CompleteAsync(
        AiRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);

        if (ThrowOnCall == Requests.Count)
        {
            throw new InvalidOperationException(
                "Queda simulada do processo no meio da execução.");
        }

        BeforeResponse?.Invoke(Requests.Count);

        var text = _responses.Count > 0
            ? _responses.Dequeue()
            : throw new InvalidOperationException(
                $"O roteiro acabou na chamada {Requests.Count}. " +
                "O motor pediu mais decisões do que o teste previu — o que normalmente " +
                "significa que o teste está incompleto, não que o motor está errado.");

        return Task.FromResult(new AiCompletion
        {
            Status = AiCompletionStatus.Succeeded,
            Text = text,
            ModelId = request.ModelId,
            Usage = new AiTokenUsage(500, 200, 0, 0),
            Duration = TimeSpan.FromMilliseconds(80),
            StopReason = "end_turn"
        });
    }
}
