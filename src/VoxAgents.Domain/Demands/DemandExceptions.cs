using VoxAgents.Domain.Abstractions;

namespace VoxAgents.Domain.Demands;

/// <summary>
/// Transição de situação não declarada na máquina de estados.
/// Carrega origem e destino para que o chamador possa reagir sem parsear texto.
/// </summary>
public sealed class InvalidDemandTransitionException : DomainException
{
    public InvalidDemandTransitionException(DemandStatus from, DemandStatus to, string detail)
        : base($"Transição inválida de '{from}' para '{to}'. {detail}")
    {
        From = from;
        To = to;
    }

    public DemandStatus From { get; }

    public DemandStatus To { get; }
}

/// <summary>
/// Transição tentada por um ator sem autoridade para ela.
///
/// Distinta de <see cref="InvalidDemandTransitionException"/> de propósito: a
/// transição é válida, o problema é quem a pediu. Essa diferença importa na
/// auditoria, onde recusa por autoridade é sinal de segurança.
/// </summary>
public sealed class TransitionRequiresHumanActorException : DomainException
{
    public TransitionRequiresHumanActorException(DemandStatus to, TransitionActor actor)
        : base($"Somente um humano pode levar uma demanda para '{to}'. Ator recebido: '{actor}'.")
    {
        To = to;
        Actor = actor;
    }

    public DemandStatus To { get; }

    public TransitionActor Actor { get; }
}

/// <summary>
/// Pré-condição de conclusão não atendida. Existe separada de
/// <see cref="InvalidDemandTransitionException"/> porque a transição
/// ReadyForHomologation → Completed é válida na tabela, mas exige evidências
/// que podem faltar (especificação: nenhuma conclusão automática).
/// </summary>
public sealed class DemandCompletionNotAllowedException(string reason)
    : DomainException($"A demanda não pode ser concluída. {reason}");
