namespace VoxAgents.Application.Abstractions;

/// <summary>
/// Entidade não encontrada. A API traduz em 404.
///
/// Carrega tipo e identificador em vez de só uma mensagem, para que o chamador
/// não precise interpretar texto.
/// </summary>
public sealed class EntityNotFoundException : Exception
{
    public EntityNotFoundException(string entityType, object identifier)
        : base($"{entityType} '{identifier}' não encontrado.")
    {
        EntityType = entityType;
        Identifier = identifier;
    }

    public string EntityType { get; }

    public object Identifier { get; }
}

/// <summary>
/// Conflito com o estado atual que não vem do domínio, por exemplo um código de
/// projeto já usado. A API traduz em 409.
/// </summary>
public sealed class ConflictException(string message) : Exception(message);
