using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using VoxAgents.Application.Abstractions;
using VoxAgents.Domain.Abstractions;
using VoxAgents.Domain.Demands;

namespace VoxAgents.Api.Infrastructure;

/// <summary>
/// Traduz exceções em respostas HTTP.
///
/// A distinção entre os códigos é de propósito e importa para quem integra:
///
/// - 404 — a entidade não existe.
/// - 409 — o pedido está bem formado, mas é incompatível com o estado atual.
///   É aqui que caem as transições inválidas: não é erro de entrada.
/// - 403 — o pedido é válido, mas o ator não tem autoridade. Recusa de segurança.
/// - 500 — falha não prevista. Nada do detalhe interno vai para a resposta.
/// </summary>
internal sealed partial class VoxAgentsExceptionHandler(
    ILogger<VoxAgentsExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        var problem = exception switch
        {
            EntityNotFoundException notFound => new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Entidade não encontrada",
                Detail = notFound.Message
            },

            // Recusa por autoridade. 403, não 409: o estado permitia, o ator não.
            TransitionRequiresHumanActorException authority => new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Ator sem autoridade para esta transição",
                Detail = authority.Message
            },

            InvalidDemandTransitionException transition => new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Transição de situação inválida",
                Detail = transition.Message
            },

            DomainException domain => new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Regra de domínio violada",
                Detail = domain.Message
            },

            ConflictException conflict => new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Conflito com o estado atual",
                Detail = conflict.Message
            },

            // Validação de argumento que escapou do validador do endpoint.
            ArgumentException argument => new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Requisição inválida",
                Detail = argument.Message
            },

            _ => null
        };

        if (problem is null)
        {
            // Falha não prevista: registra com o detalhe completo e devolve uma
            // resposta genérica. A mensagem de exceção pode conter host, usuário
            // ou caminho, e nada disso vai para o cliente.
            LogUnhandledFailure(
                logger, httpContext.Request.Method, httpContext.Request.Path, exception);

            problem = new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "Erro interno",
                Detail = "A operação falhou. Consulte os logs da aplicação."
            };
        }
        else
        {
            LogRequestRejected(
                logger, httpContext.Request.Method, httpContext.Request.Path,
                problem.Status, problem.Title);
        }

        problem.Instance = httpContext.Request.Path;
        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;

        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken).ConfigureAwait(false);

        return true;
    }

    // Delegados gerados: este caminho é percorrido por toda requisição que falha.
    [LoggerMessage(EventId = 2000, Level = LogLevel.Error,
        Message = "Falha não tratada ao processar {Method} {Path}.")]
    private static partial void LogUnhandledFailure(
        ILogger logger, string method, string path, Exception exception);

    [LoggerMessage(EventId = 2001, Level = LogLevel.Warning,
        Message = "Requisição recusada em {Method} {Path}: {Status} — {Title}")]
    private static partial void LogRequestRejected(
        ILogger logger, string method, string path, int? status, string? title);
}
