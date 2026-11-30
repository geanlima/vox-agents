namespace VoxAgents.Api.Infrastructure;

/// <summary>
/// Identificação de quem está operando a API.
///
/// <b>Isto não é autenticação.</b> É identificação declarada, exigida para que
/// toda operação tenha um autor registrado na auditoria. Autenticação e
/// autorização entram na Sprint 05, com a interface administrativa.
///
/// A escolha de exigir o cabeçalho, em vez de assumir um autor padrão, é
/// deliberada: um registro de auditoria que diz "system" quando foi uma pessoa
/// é pior que nenhum registro, porque parece informação.
/// </summary>
internal static class ActorContext
{
    internal const string HeaderName = "X-VoxAgents-Actor";
    internal const int MaxLength = 200;

    /// <summary>
    /// Lê o ator da requisição. Devolve null quando ausente ou inválido, e o
    /// chamador responde 400.
    /// </summary>
    internal static string? TryGetActorId(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.Request.Headers.TryGetValue(HeaderName, out var values))
        {
            return null;
        }

        var value = values.ToString().Trim();

        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxLength)
        {
            return null;
        }

        // Caracteres de controle em cabeçalho terminam em log e em auditoria.
        return value.Any(char.IsControl) ? null : value;
    }

    /// <summary>Resultado 400 padronizado para ator ausente.</summary>
    internal static IResult MissingActorResult() => Results.Problem(
        title: "Ator não identificado",
        detail: $"O cabeçalho '{HeaderName}' é obrigatório e identifica quem está executando a operação. " +
                "Toda operação precisa de um autor registrado na auditoria.",
        statusCode: StatusCodes.Status400BadRequest);
}
