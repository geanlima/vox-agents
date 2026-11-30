using FluentValidation;

namespace VoxAgents.Api.Infrastructure;

/// <summary>
/// Valida o corpo da requisição com o validador FluentValidation registrado para
/// o tipo, antes de chamar o caso de uso.
///
/// Devolve 400 com <c>ValidationProblemDetails</c>, que lista o erro por campo.
/// Uma resposta que só diz "requisição inválida" obriga quem integra a adivinhar.
/// </summary>
internal sealed class ValidationFilter<T>(IValidator<T> validator) : IEndpointFilter
    where T : class
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var argument = context.Arguments.OfType<T>().FirstOrDefault();

        if (argument is null)
        {
            return Results.Problem(
                title: "Corpo da requisição ausente",
                detail: $"Era esperado um corpo do tipo '{typeof(T).Name}'.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var result = await validator.ValidateAsync(argument, context.HttpContext.RequestAborted)
            .ConfigureAwait(false);

        if (result.IsValid)
        {
            return await next(context).ConfigureAwait(false);
        }

        var errors = result.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray(), StringComparer.Ordinal);

        return Results.ValidationProblem(errors);
    }
}

internal static class ValidationFilterExtensions
{
    /// <summary>Acrescenta a validação do corpo ao endpoint.</summary>
    internal static RouteHandlerBuilder WithValidation<T>(this RouteHandlerBuilder builder)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .AddEndpointFilter<ValidationFilter<T>>()
            .ProducesValidationProblem();
    }
}
