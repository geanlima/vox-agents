using System.Collections.Frozen;

namespace VoxAgents.Domain.Demands;

/// <summary>
/// Máquina de estados da demanda.
///
/// A tabela abaixo é a única autoridade sobre o que é permitido. Nada é inferido
/// da ordem do enum, de convenção de nome ou de regra implícita: se um par
/// origem/destino não está declarado aqui, a transição é inválida.
///
/// Decisão deliberada (ADR-005): esta tabela é código C# determinístico, não uma
/// instrução no prompt de um agente. Um modelo que responda
/// "status": "Completed" não conclui nada.
/// </summary>
public static class DemandStatusMachine
{
    /// <summary>
    /// Situações terminais: não têm nenhuma transição de saída.
    /// </summary>
    public static readonly FrozenSet<DemandStatus> TerminalStatuses =
        new[] { DemandStatus.Completed, DemandStatus.Cancelled }.ToFrozenSet();

    /// <summary>
    /// Destinos que só um humano pode alcançar.
    ///
    /// A tabela de transições diz o que é possível; esta lista diz <b>quem</b> pode.
    /// Sem ela, a transição AwaitingApproval → Approved seria válida para um agente,
    /// e um agente aprovaria o próprio trabalho — exatamente o que a especificação
    /// proíbe (item 18, regra 15). O mesmo vale para concluir e para cancelar.
    /// </summary>
    public static readonly FrozenSet<DemandStatus> HumanOnlyDestinations =
        new[] { DemandStatus.Approved, DemandStatus.Completed, DemandStatus.Cancelled }.ToFrozenSet();

    /// <summary>True se alcançar <paramref name="to"/> exige um ator humano.</summary>
    public static bool RequiresHumanActor(DemandStatus to) => HumanOnlyDestinations.Contains(to);

    /// <summary>
    /// Situações a partir das quais o trabalho pode ser retomado depois de
    /// <see cref="DemandStatus.Blocked"/> ou <see cref="DemandStatus.Paused"/>.
    /// </summary>
    private static readonly DemandStatus[] ResumableStatuses =
    [
        DemandStatus.Assigned,
        DemandStatus.Analyzing,
        DemandStatus.AwaitingInformation,
        DemandStatus.AwaitingApproval,
        DemandStatus.Planning,
        DemandStatus.InDevelopment,
        DemandStatus.Rework,
        DemandStatus.ReadyForTesting,
        DemandStatus.ReadyForReview,
        DemandStatus.ReadyForHomologation
    ];

    private static readonly FrozenDictionary<DemandStatus, FrozenSet<DemandStatus>> Transitions =
        BuildTransitions();

    private static FrozenDictionary<DemandStatus, FrozenSet<DemandStatus>> BuildTransitions()
    {
        // Toda situação de trabalho pode ser bloqueada ou cancelada. Repetir esses
        // dois destinos em cada linha esconderia a estrutura do fluxo, então eles
        // são acrescentados adiante, de forma explícita.
        var map = new Dictionary<DemandStatus, DemandStatus[]>
        {
            [DemandStatus.Created] = [DemandStatus.Assigned],

            [DemandStatus.Assigned] = [DemandStatus.Analyzing, DemandStatus.Paused],

            [DemandStatus.Analyzing] =
                [DemandStatus.AwaitingInformation, DemandStatus.AwaitingApproval, DemandStatus.Paused],

            // Informação recebida devolve a demanda à análise.
            [DemandStatus.AwaitingInformation] = [DemandStatus.Analyzing, DemandStatus.Paused],

            // O gestor aprova, ou devolve para nova análise. Não existe caminho
            // daqui para o desenvolvimento sem passar por Approved.
            [DemandStatus.AwaitingApproval] =
                [DemandStatus.Approved, DemandStatus.Analyzing, DemandStatus.Paused],

            [DemandStatus.Approved] = [DemandStatus.Planning],

            [DemandStatus.Planning] =
                [DemandStatus.InDevelopment, DemandStatus.AwaitingInformation, DemandStatus.Paused],

            [DemandStatus.InDevelopment] =
                [DemandStatus.Building, DemandStatus.AwaitingInformation, DemandStatus.Paused],

            // Compilação só tem dois desfechos possíveis, e nenhum deles é presumido.
            [DemandStatus.Building] = [DemandStatus.ReadyForTesting, DemandStatus.BuildFailed],

            [DemandStatus.BuildFailed] = [DemandStatus.InDevelopment],

            [DemandStatus.ReadyForTesting] = [DemandStatus.InTesting, DemandStatus.Paused],

            // Quem decide aqui é o tester, não o desenvolvedor.
            [DemandStatus.InTesting] = [DemandStatus.ReadyForReview, DemandStatus.TestFailed],

            [DemandStatus.TestFailed] = [DemandStatus.Rework],

            [DemandStatus.Rework] = [DemandStatus.InDevelopment, DemandStatus.Paused],

            [DemandStatus.ReadyForReview] = [DemandStatus.InReview, DemandStatus.Paused],

            [DemandStatus.InReview] = [DemandStatus.ReadyForHomologation, DemandStatus.ReviewFailed],

            [DemandStatus.ReviewFailed] = [DemandStatus.Rework],

            // Homologação humana: aprova e conclui, ou devolve para retrabalho.
            [DemandStatus.ReadyForHomologation] = [DemandStatus.Completed, DemandStatus.Rework],

            // Bloqueio e pausa retomam o fluxo em uma situação de trabalho.
            [DemandStatus.Blocked] = ResumableStatuses,
            [DemandStatus.Paused] = ResumableStatuses,

            // Terminais.
            [DemandStatus.Completed] = [],
            [DemandStatus.Cancelled] = []
        };

        var result = new Dictionary<DemandStatus, FrozenSet<DemandStatus>>();

        foreach (var status in Enum.GetValues<DemandStatus>())
        {
            if (!map.TryGetValue(status, out var destinations))
            {
                throw new InvalidOperationException(
                    $"A situação '{status}' não foi declarada na máquina de estados. " +
                    "Todo valor de DemandStatus precisa de uma linha, mesmo que vazia.");
            }

            var set = new HashSet<DemandStatus>(destinations);

            // Terminal não sai para lugar nenhum, nem para Blocked ou Cancelled.
            if (!TerminalStatuses.Contains(status))
            {
                set.Add(DemandStatus.Blocked);
                set.Add(DemandStatus.Cancelled);
                set.Remove(status); // transição para a própria situação nunca é válida
            }

            result[status] = set.ToFrozenSet();
        }

        return result.ToFrozenDictionary();
    }

    /// <summary>Destinos válidos a partir de <paramref name="from"/>.</summary>
    public static FrozenSet<DemandStatus> AllowedTransitionsFrom(DemandStatus from) =>
        Transitions.TryGetValue(from, out var allowed) ? allowed : FrozenSet<DemandStatus>.Empty;

    /// <summary>True se a transição está declarada como válida.</summary>
    public static bool IsValidTransition(DemandStatus from, DemandStatus to) =>
        AllowedTransitionsFrom(from).Contains(to);

    /// <summary>True se a situação não admite nenhuma transição de saída.</summary>
    public static bool IsTerminal(DemandStatus status) => TerminalStatuses.Contains(status);

    /// <summary>
    /// Garante a validade da transição. A mensagem diz qual transição foi tentada
    /// e quais eram as alternativas: erro de fluxo precisa ser diagnosticável sem
    /// consultar o código-fonte.
    /// </summary>
    public static void EnsureValidTransition(DemandStatus from, DemandStatus to)
    {
        if (IsValidTransition(from, to))
        {
            return;
        }

        var allowed = AllowedTransitionsFrom(from);

        var detail = allowed.Count == 0
            ? $"'{from}' é uma situação terminal e não admite nenhuma transição."
            : $"A partir de '{from}', as transições válidas são: {string.Join(", ", allowed.Order())}.";

        throw new InvalidDemandTransitionException(from, to, detail);
    }
}
