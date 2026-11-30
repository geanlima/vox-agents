using VoxAgents.Domain.Demands;

namespace VoxAgents.UnitTests.Demands;

/// <summary>
/// Cobertura exaustiva da máquina de estados.
///
/// O conjunto esperado de destinos é escrito aqui de forma <b>independente</b> da
/// implementação, status por status. Não é derivado da própria máquina: um teste
/// que pergunta à máquina o que ela permite e depois confirma que ela permite
/// aquilo não testa nada. Se a tabela de transições mudar, estes testes quebram,
/// e é isso que se quer.
/// </summary>
public sealed class DemandStatusMachineTests
{
    /// <summary>
    /// Situações a partir das quais o trabalho pode ser retomado depois de
    /// bloqueio ou pausa. Repetido aqui de propósito, pelo mesmo motivo acima.
    /// </summary>
    private static readonly DemandStatus[] Resumable =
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

    public static TheoryData<DemandStatus, DemandStatus[]> TabelaEsperada()
    {
        var data = new TheoryData<DemandStatus, DemandStatus[]>
        {
            { DemandStatus.Created, [DemandStatus.Assigned, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.Assigned, [DemandStatus.Analyzing, DemandStatus.Paused, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.Analyzing, [DemandStatus.AwaitingInformation, DemandStatus.AwaitingApproval, DemandStatus.Paused, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.AwaitingInformation, [DemandStatus.Analyzing, DemandStatus.Paused, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.AwaitingApproval, [DemandStatus.Approved, DemandStatus.Analyzing, DemandStatus.Paused, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.Approved, [DemandStatus.Planning, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.Planning, [DemandStatus.InDevelopment, DemandStatus.AwaitingInformation, DemandStatus.Paused, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.InDevelopment, [DemandStatus.Building, DemandStatus.AwaitingInformation, DemandStatus.Paused, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.Building, [DemandStatus.ReadyForTesting, DemandStatus.BuildFailed, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.BuildFailed, [DemandStatus.InDevelopment, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.ReadyForTesting, [DemandStatus.InTesting, DemandStatus.Paused, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.InTesting, [DemandStatus.ReadyForReview, DemandStatus.TestFailed, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.TestFailed, [DemandStatus.Rework, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.Rework, [DemandStatus.InDevelopment, DemandStatus.Paused, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.ReadyForReview, [DemandStatus.InReview, DemandStatus.Paused, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.InReview, [DemandStatus.ReadyForHomologation, DemandStatus.ReviewFailed, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.ReviewFailed, [DemandStatus.Rework, DemandStatus.Blocked, DemandStatus.Cancelled] },

            { DemandStatus.ReadyForHomologation, [DemandStatus.Completed, DemandStatus.Rework, DemandStatus.Blocked, DemandStatus.Cancelled] },

            // Terminais: nenhuma saída.
            { DemandStatus.Completed, [] },
            { DemandStatus.Cancelled, [] },

            // Bloqueio retoma o trabalho ou é cancelado. Não sai para si mesmo.
            { DemandStatus.Blocked, [.. Resumable, DemandStatus.Cancelled] },

            // Pausa retoma, pode ser bloqueada ou cancelada.
            { DemandStatus.Paused, [.. Resumable, DemandStatus.Blocked, DemandStatus.Cancelled] }
        };

        return data;
    }

    [Fact]
    public void Enum_TemExatamenteOsVinteEDoisStatusDaEspecificacao()
    {
        Enum.GetValues<DemandStatus>().Length.ShouldBe(
            22,
            "A especificação define 22 situações. Acrescentar uma exige declarar suas transições.");
    }

    [Fact]
    public void TabelaDoTeste_CobreTodosOsStatusDoEnum()
    {
        // Garante que o próprio teste não envelheça em silêncio.
        var cobertos = TabelaEsperada()
            .Select(row => row.Data.Item1)
            .ToHashSet();

        foreach (var status in Enum.GetValues<DemandStatus>())
        {
            cobertos.ShouldContain(status, $"A situação '{status}' não tem expectativa declarada no teste.");
        }
    }

    [Theory]
    [MemberData(nameof(TabelaEsperada))]
    public void AllowedTransitionsFrom_DevolveExatamenteOEsperado(
        DemandStatus from, DemandStatus[] esperados)
    {
        var obtidos = DemandStatusMachine.AllowedTransitionsFrom(from).Order().ToArray();

        obtidos.ShouldBe(esperados.Order().ToArray());
    }

    [Theory]
    [MemberData(nameof(TabelaEsperada))]
    public void EnsureValidTransition_RejeitaTodaTransicaoNaoDeclarada(
        DemandStatus from, DemandStatus[] esperados)
    {
        // Este é o critério de aceite da Fase C: para CADA um dos 22 status,
        // toda transição fora do conjunto declarado deve lançar exceção.
        var permitidos = esperados.ToHashSet();

        foreach (var to in Enum.GetValues<DemandStatus>())
        {
            if (permitidos.Contains(to))
            {
                Should.NotThrow(
                    () => DemandStatusMachine.EnsureValidTransition(from, to),
                    $"'{from}' → '{to}' deveria ser permitida.");
                continue;
            }

            var ex = Should.Throw<InvalidDemandTransitionException>(
                () => DemandStatusMachine.EnsureValidTransition(from, to),
                $"'{from}' → '{to}' deveria ser rejeitada.");

            ex.From.ShouldBe(from);
            ex.To.ShouldBe(to);

            // A mensagem precisa dizer qual transição foi tentada: erro de fluxo
            // tem de ser diagnosticável sem abrir o código.
            ex.Message.ShouldContain(from.ToString());
            ex.Message.ShouldContain(to.ToString());
        }
    }

    [Theory]
    [MemberData(nameof(TabelaEsperada))]
    public void NenhumStatus_TransicionaParaSiMesmo(DemandStatus from, DemandStatus[] esperados)
    {
        esperados.ShouldNotContain(from);
        DemandStatusMachine.IsValidTransition(from, from).ShouldBeFalse();
    }

    [Theory]
    [InlineData(DemandStatus.Completed)]
    [InlineData(DemandStatus.Cancelled)]
    public void StatusTerminal_NaoAdmiteNenhumaSaida(DemandStatus terminal)
    {
        DemandStatusMachine.IsTerminal(terminal).ShouldBeTrue();
        DemandStatusMachine.AllowedTransitionsFrom(terminal).ShouldBeEmpty();

        foreach (var to in Enum.GetValues<DemandStatus>())
        {
            var ex = Should.Throw<InvalidDemandTransitionException>(
                () => DemandStatusMachine.EnsureValidTransition(terminal, to));

            ex.Message.ShouldContain("terminal");
        }
    }

    [Fact]
    public void Completed_SoEAlcancavelDeReadyForHomologation()
    {
        var origens = Enum.GetValues<DemandStatus>()
            .Where(s => DemandStatusMachine.IsValidTransition(s, DemandStatus.Completed))
            .ToArray();

        origens.ShouldBe([DemandStatus.ReadyForHomologation]);
    }

    [Fact]
    public void Approved_SoEAlcancavelDeAwaitingApproval()
    {
        var origens = Enum.GetValues<DemandStatus>()
            .Where(s => DemandStatusMachine.IsValidTransition(s, DemandStatus.Approved))
            .ToArray();

        origens.ShouldBe([DemandStatus.AwaitingApproval]);
    }

    [Fact]
    public void InDevelopment_NaoEAlcancavelSemPassarPorApproved()
    {
        // Não deve existir atalho de Analyzing ou AwaitingApproval direto para
        // o desenvolvimento: o caminho obrigatório é Approved → Planning.
        DemandStatusMachine.IsValidTransition(DemandStatus.Analyzing, DemandStatus.InDevelopment)
            .ShouldBeFalse();
        DemandStatusMachine.IsValidTransition(DemandStatus.AwaitingApproval, DemandStatus.InDevelopment)
            .ShouldBeFalse();
        DemandStatusMachine.IsValidTransition(DemandStatus.Approved, DemandStatus.InDevelopment)
            .ShouldBeFalse();

        DemandStatusMachine.IsValidTransition(DemandStatus.Approved, DemandStatus.Planning)
            .ShouldBeTrue();
        DemandStatusMachine.IsValidTransition(DemandStatus.Planning, DemandStatus.InDevelopment)
            .ShouldBeTrue();
    }

    [Fact]
    public void BlockedECancelled_SaoAlcancaveisDeTodaSituacaoNaoTerminal()
    {
        foreach (var from in Enum.GetValues<DemandStatus>().Where(s => !DemandStatusMachine.IsTerminal(s)))
        {
            DemandStatusMachine.IsValidTransition(from, DemandStatus.Cancelled)
                .ShouldBeTrue($"'{from}' deveria poder ser cancelada.");

            if (from != DemandStatus.Blocked)
            {
                DemandStatusMachine.IsValidTransition(from, DemandStatus.Blocked)
                    .ShouldBeTrue($"'{from}' deveria poder ser bloqueada.");
            }
        }
    }

    [Theory]
    [InlineData(DemandStatus.Approved)]
    [InlineData(DemandStatus.Completed)]
    [InlineData(DemandStatus.Cancelled)]
    public void DestinosDeAutoridadeHumana_EstaoDeclarados(DemandStatus destino)
    {
        DemandStatusMachine.RequiresHumanActor(destino).ShouldBeTrue();
    }

    [Fact]
    public void NenhumOutroDestino_ExigeAtorHumano()
    {
        var exigem = Enum.GetValues<DemandStatus>()
            .Where(DemandStatusMachine.RequiresHumanActor)
            .Order()
            .ToArray();

        exigem.ShouldBe(
            new[] { DemandStatus.Approved, DemandStatus.Completed, DemandStatus.Cancelled }.Order().ToArray());
    }
}
