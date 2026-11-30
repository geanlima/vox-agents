namespace VoxAgents.Domain.Abstractions;

/// <summary>
/// Violação de uma regra de domínio. Distinta de erro de infraestrutura e de erro
/// de entrada: a API traduz esta exceção em 409 Conflict, porque o pedido estava
/// bem formado mas é incompatível com o estado atual.
/// </summary>
public abstract class DomainException(string message) : Exception(message);
