using Microsoft.Extensions.Options;

namespace VoxAgents.Infrastructure.Ai;

/// <summary>
/// Configuração do provedor Anthropic.
///
/// A chave vem de user-secrets em desenvolvimento e de variável de ambiente em
/// produção (ADR-008). Nunca de arquivo versionado, e nunca aparece em log.
/// </summary>
public sealed class AnthropicOptions
{
    public const string SectionName = "Ai:Anthropic";

    /// <summary>
    /// Chave de API. Vazia significa provedor não configurado, o que é um estado
    /// válido: a plataforma sobe, reporta o provedor como indisponível e os
    /// testes que dependem dele são marcados como ignorados.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>Modelo usado quando o agente não especifica um.</summary>
    public string DefaultModelId { get; set; } = "claude-opus-5-5";

    /// <summary>Timeout de uma chamada ao provedor.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Tentativas automáticas do SDK em falha transitória (429, 5xx, rede).
    /// Independente das re-solicitações por resposta não conforme, que são do
    /// <c>AiCompletionService</c> e têm outra causa.
    /// </summary>
    public int MaxRetries { get; set; } = 2;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}

/// <summary>
/// Validação da configuração.
///
/// Escrita à mão em vez de anotações de dados por dois motivos: evita uma
/// dependência só para isso, e permite que a mensagem diga o que fazer, não
/// apenas que o valor é inválido.
///
/// A ausência de chave <b>não</b> é erro de configuração: é um estado válido,
/// tratado pelo registro de provedores.
/// </summary>
internal sealed class AnthropicOptionsValidator : IValidateOptions<AnthropicOptions>
{
    private static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(30);

    public ValidateOptionsResult Validate(string? name, AnthropicOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.DefaultModelId))
        {
            failures.Add(
                $"'{AnthropicOptions.SectionName}:DefaultModelId' não pode ser vazio. " +
                "Valor sugerido: claude-opus-5-5.");
        }

        if (options.Timeout < MinTimeout || options.Timeout > MaxTimeout)
        {
            failures.Add(
                $"'{AnthropicOptions.SectionName}:Timeout' é {options.Timeout} e precisa estar entre " +
                $"{MinTimeout} e {MaxTimeout}. Análise de legado é demorada, e um timeout curto " +
                "cancela a chamada depois de já tê-la pago.");
        }

        if (options.MaxRetries is < 0 or > 5)
        {
            failures.Add(
                $"'{AnthropicOptions.SectionName}:MaxRetries' é {options.MaxRetries} e precisa estar " +
                "entre 0 e 5. Cada tentativa de falha transitória é cobrada.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
