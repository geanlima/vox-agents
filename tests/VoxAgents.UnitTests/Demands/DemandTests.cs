using VoxAgents.Domain.Demands;

namespace VoxAgents.UnitTests.Demands;

/// <summary>
/// Comportamento da demanda: autoridade de transição, limite de retrabalho e as
/// pré-condições de conclusão.
/// </summary>
public sealed class DemandTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid ProjectId = Guid.CreateVersion7();
    private static readonly Guid AgentId = Guid.CreateVersion7();

    private static Demand NewDemand() => Demand.Create(
        ProjectId, "Validar CPF no cadastro de cliente",
        "O cadastro aceita CPF inválido.", DemandType.Bug, DemandPriority.High, Now);

    /// <summary>Leva a demanda até a situação pedida por um caminho válido.</summary>
    private static Demand DemandAt(DemandStatus target)
    {
        var demand = NewDemand();

        if (target == DemandStatus.Created)
        {
            return demand;
        }

        demand.Assign(AgentId, Now, TransitionActor.Human, "gestor");

        if (target == DemandStatus.Assigned)
        {
            return demand;
        }

        demand.TransitionTo(DemandStatus.Analyzing, Now, TransitionActor.Agent, "arthur");

        if (target == DemandStatus.Analyzing)
        {
            return demand;
        }

        demand.TransitionTo(DemandStatus.AwaitingApproval, Now, TransitionActor.Agent, "arthur");

        if (target == DemandStatus.AwaitingApproval)
        {
            return demand;
        }

        demand.AddAnalysis(NewAnalysis(demand.Id));
        demand.RegisterApproval(Now, "gestor");

        if (target == DemandStatus.Approved)
        {
            return demand;
        }

        var path = new[]
        {
            DemandStatus.Planning,
            DemandStatus.InDevelopment,
            DemandStatus.Building,
            DemandStatus.ReadyForTesting,
            DemandStatus.InTesting,
            DemandStatus.ReadyForReview,
            DemandStatus.InReview,
            DemandStatus.ReadyForHomologation
        };

        foreach (var status in path)
        {
            demand.TransitionTo(status, Now, TransitionActor.Agent, "arthur");

            if (status == target)
            {
                return demand;
            }
        }

        return demand;
    }

    private static DemandAnalysis NewAnalysis(Guid demandId) => DemandAnalysis.Create(
        demandId, AgentId,
        "A validação vive em n_cst_validacao.of_valida_documento.",
        "23 arquivos pesquisados, 7 lidos, 3 objetos identificados.",
        Now);

    // --- Criação -----------------------------------------------------------

    [Fact]
    public void Create_ComecaEmCreatedComComplexidadeDesconhecida()
    {
        var demand = NewDemand();

        demand.Status.ShouldBe(DemandStatus.Created);
        demand.Complexity.ShouldBe(DemandComplexity.Unknown);
        demand.IsApproved.ShouldBeFalse();
        demand.HasAnalysis.ShouldBeFalse();
        demand.ReworkCycles.ShouldBe(0);
        demand.MaxAutomaticReworkCycles.ShouldBe(Demand.DefaultMaxAutomaticReworkCycles);
    }

    [Fact]
    public void Create_RegistraOPrimeiroItemDeHistorico()
    {
        var demand = NewDemand();

        demand.StatusHistory.Count.ShouldBe(1);
        var primeiro = demand.StatusHistory.Single();
        primeiro.FromStatus.ShouldBeNull();
        primeiro.ToStatus.ShouldBe(DemandStatus.Created);
    }

    [Fact]
    public void Create_RejeitaProjetoVazio()
    {
        Should.Throw<ArgumentException>(() => Demand.Create(
            Guid.Empty, "t", "d", DemandType.Bug, DemandPriority.Low, Now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RejeitaTituloVazio(string titulo)
    {
        Should.Throw<ArgumentException>(() => Demand.Create(
            ProjectId, titulo, "d", DemandType.Bug, DemandPriority.Low, Now));
    }

    // --- Autoridade de transição -------------------------------------------

    [Fact]
    public void TransitionTo_Approved_PorAgente_ERecusado()
    {
        var demand = DemandAt(DemandStatus.AwaitingApproval);
        demand.AddAnalysis(NewAnalysis(demand.Id));

        var ex = Should.Throw<TransitionRequiresHumanActorException>(
            () => demand.TransitionTo(DemandStatus.Approved, Now, TransitionActor.Agent, "arthur"));

        ex.Actor.ShouldBe(TransitionActor.Agent);
        ex.To.ShouldBe(DemandStatus.Approved);

        // Nada mudou: a recusa acontece antes de qualquer efeito.
        demand.Status.ShouldBe(DemandStatus.AwaitingApproval);
        demand.IsApproved.ShouldBeFalse();
    }

    [Fact]
    public void TransitionTo_Completed_PorAgente_ERecusado()
    {
        var demand = DemandAt(DemandStatus.ReadyForHomologation);

        Should.Throw<TransitionRequiresHumanActorException>(
            () => demand.TransitionTo(DemandStatus.Completed, Now, TransitionActor.Agent, "arthur"));

        demand.Status.ShouldBe(DemandStatus.ReadyForHomologation);
    }

    [Fact]
    public void TransitionTo_Cancelled_PorAgente_ERecusado()
    {
        var demand = DemandAt(DemandStatus.Analyzing);

        Should.Throw<TransitionRequiresHumanActorException>(
            () => demand.TransitionTo(DemandStatus.Cancelled, Now, TransitionActor.Agent, "arthur"));

        demand.Status.ShouldBe(DemandStatus.Analyzing);
    }

    [Fact]
    public void TransitionTo_Blocked_PorAgente_EPermitido()
    {
        // Um agente deve poder declarar impedimento. É o oposto de esconder falha.
        var demand = DemandAt(DemandStatus.Analyzing);

        demand.TransitionTo(DemandStatus.Blocked, Now, TransitionActor.Agent, "arthur", "Falta acesso ao banco.");

        demand.Status.ShouldBe(DemandStatus.Blocked);
    }

    // --- Aprovação ---------------------------------------------------------

    [Fact]
    public void RegisterApproval_ExigeAnalisePersistida()
    {
        var demand = DemandAt(DemandStatus.AwaitingApproval);

        var ex = Should.Throw<DemandCompletionNotAllowedException>(
            () => demand.RegisterApproval(Now, "gestor"));

        ex.Message.ShouldContain("análise");
        demand.IsApproved.ShouldBeFalse();
    }

    [Fact]
    public void RegisterApproval_ExigeSituacaoAwaitingApproval()
    {
        var demand = DemandAt(DemandStatus.Analyzing);
        demand.AddAnalysis(NewAnalysis(demand.Id));

        Should.Throw<InvalidDemandTransitionException>(() => demand.RegisterApproval(Now, "gestor"));
    }

    [Fact]
    public void RegisterApproval_GravaAutorEData()
    {
        var demand = DemandAt(DemandStatus.AwaitingApproval);
        demand.AddAnalysis(NewAnalysis(demand.Id));

        demand.RegisterApproval(Now, "  gestor  ");

        demand.IsApproved.ShouldBeTrue();
        demand.ApprovedBy.ShouldBe("gestor");
        demand.ApprovedAt.ShouldBe(Now);
        demand.Status.ShouldBe(DemandStatus.Approved);
    }

    // --- Conclusão ---------------------------------------------------------

    [Fact]
    public void Complete_PorCaminhoCompleto_Conclui()
    {
        var demand = DemandAt(DemandStatus.ReadyForHomologation);

        demand.Complete(Now, "gestor");

        demand.Status.ShouldBe(DemandStatus.Completed);
        demand.CompletedAt.ShouldBe(Now);
    }

    [Fact]
    public void Complete_SemAnalise_ERecusado()
    {
        // Monta o caminho sem nunca anexar análise: a aprovação é forçada na mão
        // para isolar exatamente a pré-condição de análise.
        var demand = NewDemand();
        demand.Assign(AgentId, Now, TransitionActor.Human, "gestor");
        demand.TransitionTo(DemandStatus.Analyzing, Now, TransitionActor.Agent, "arthur");
        demand.TransitionTo(DemandStatus.AwaitingApproval, Now, TransitionActor.Agent, "arthur");

        var ex = Should.Throw<DemandCompletionNotAllowedException>(() => demand.Complete(Now, "gestor"));

        ex.Message.ShouldContain("análise");
        demand.Status.ShouldBe(DemandStatus.AwaitingApproval);
    }

    [Fact]
    public void Complete_SemAprovacaoHumana_ERecusado()
    {
        var demand = NewDemand();
        demand.Assign(AgentId, Now, TransitionActor.Human, "gestor");
        demand.TransitionTo(DemandStatus.Analyzing, Now, TransitionActor.Agent, "arthur");
        demand.AddAnalysis(NewAnalysis(demand.Id));
        demand.TransitionTo(DemandStatus.AwaitingApproval, Now, TransitionActor.Agent, "arthur");

        var ex = Should.Throw<DemandCompletionNotAllowedException>(() => demand.Complete(Now, "gestor"));

        ex.Message.ShouldContain("aprovação");
        demand.Status.ShouldBeOneOf(DemandStatus.AwaitingApproval);
    }

    [Theory]
    [InlineData(DemandStatus.Created)]
    [InlineData(DemandStatus.Assigned)]
    [InlineData(DemandStatus.Analyzing)]
    [InlineData(DemandStatus.AwaitingApproval)]
    [InlineData(DemandStatus.Approved)]
    [InlineData(DemandStatus.Planning)]
    [InlineData(DemandStatus.InDevelopment)]
    [InlineData(DemandStatus.Building)]
    [InlineData(DemandStatus.ReadyForTesting)]
    [InlineData(DemandStatus.InTesting)]
    [InlineData(DemandStatus.ReadyForReview)]
    [InlineData(DemandStatus.InReview)]
    public void Complete_DeQualquerSituacaoAnteriorAHomologacao_ERecusado(DemandStatus situacao)
    {
        // Nenhum atalho para a conclusão. A única porta é ReadyForHomologation.
        var demand = DemandAt(situacao);

        Should.Throw<Exception>(() => demand.Complete(Now, "gestor"));

        demand.Status.ShouldNotBe(DemandStatus.Completed);
    }

    // --- Limite de retrabalho ----------------------------------------------

    [Fact]
    public void Rework_PorAgente_AposTresCiclos_BloqueiaEPedeHumano()
    {
        var demand = DemandAt(DemandStatus.ReadyForHomologation);

        // Três ciclos automáticos: permitidos.
        for (var ciclo = 1; ciclo <= Demand.DefaultMaxAutomaticReworkCycles; ciclo++)
        {
            var alcancado = demand.TransitionTo(
                DemandStatus.Rework, Now, TransitionActor.Agent, "helena", $"Reprovado no ciclo {ciclo}.");

            alcancado.ShouldBe(DemandStatus.Rework);
            demand.ReworkCycles.ShouldBe(ciclo);

            // Volta ao caminho até a homologação para o próximo ciclo.
            demand.TransitionTo(DemandStatus.InDevelopment, Now, TransitionActor.Agent, "arthur");
            demand.TransitionTo(DemandStatus.Building, Now, TransitionActor.Agent, "arthur");
            demand.TransitionTo(DemandStatus.ReadyForTesting, Now, TransitionActor.Agent, "arthur");
            demand.TransitionTo(DemandStatus.InTesting, Now, TransitionActor.Agent, "helena");
            demand.TransitionTo(DemandStatus.ReadyForReview, Now, TransitionActor.Agent, "helena");
            demand.TransitionTo(DemandStatus.InReview, Now, TransitionActor.Agent, "victor");
            demand.TransitionTo(DemandStatus.ReadyForHomologation, Now, TransitionActor.Agent, "victor");
        }

        // Quarto: desvia para bloqueio.
        var resultado = demand.TransitionTo(
            DemandStatus.Rework, Now, TransitionActor.Agent, "helena", "Reprovado de novo.");

        resultado.ShouldBe(DemandStatus.Blocked);
        demand.Status.ShouldBe(DemandStatus.Blocked);
        demand.ReworkCycles.ShouldBe(4);

        var ultimo = demand.StatusHistory.Last();
        ultimo.ToStatus.ShouldBe(DemandStatus.Blocked);
        ultimo.Reason.ShouldNotBeNull();
        ultimo.Reason.ShouldContain("Intervenção humana necessária");
        ultimo.Reason.ShouldContain("Reprovado de novo.");
    }

    [Fact]
    public void Rework_PorHumano_NaoEstaSujeitoAoLimite()
    {
        var demand = DemandAt(DemandStatus.ReadyForHomologation);
        demand.TransitionTo(DemandStatus.Rework, Now, TransitionActor.Agent, "helena");

        // Força o contador acima do limite para isolar a regra do ator.
        for (var i = 0; i < Demand.DefaultMaxAutomaticReworkCycles; i++)
        {
            demand.TransitionTo(DemandStatus.InDevelopment, Now, TransitionActor.Agent, "arthur");
            demand.TransitionTo(DemandStatus.Building, Now, TransitionActor.Agent, "arthur");
            demand.TransitionTo(DemandStatus.ReadyForTesting, Now, TransitionActor.Agent, "arthur");
            demand.TransitionTo(DemandStatus.InTesting, Now, TransitionActor.Agent, "helena");
            demand.TransitionTo(DemandStatus.TestFailed, Now, TransitionActor.Agent, "helena");
            demand.TransitionTo(DemandStatus.Rework, Now, TransitionActor.Human, "gestor");
        }

        demand.ReworkCycles.ShouldBeGreaterThan(Demand.DefaultMaxAutomaticReworkCycles);
        demand.Status.ShouldBe(DemandStatus.Rework);
    }

    [Fact]
    public void Rework_RespeitaLimiteConfiguradoNaDemanda()
    {
        var demand = Demand.Create(
            ProjectId, "t", "d", DemandType.Bug, DemandPriority.Low, Now,
            maxAutomaticReworkCycles: 1);

        demand.Assign(AgentId, Now, TransitionActor.Human, "gestor");
        demand.TransitionTo(DemandStatus.Analyzing, Now, TransitionActor.Agent, "arthur");
        demand.AddAnalysis(NewAnalysis(demand.Id));
        demand.TransitionTo(DemandStatus.AwaitingApproval, Now, TransitionActor.Agent, "arthur");
        demand.RegisterApproval(Now, "gestor");
        demand.TransitionTo(DemandStatus.Planning, Now, TransitionActor.Agent, "arthur");
        demand.TransitionTo(DemandStatus.InDevelopment, Now, TransitionActor.Agent, "arthur");
        demand.TransitionTo(DemandStatus.Building, Now, TransitionActor.Agent, "arthur");
        demand.TransitionTo(DemandStatus.ReadyForTesting, Now, TransitionActor.Agent, "arthur");
        demand.TransitionTo(DemandStatus.InTesting, Now, TransitionActor.Agent, "helena");
        demand.TransitionTo(DemandStatus.TestFailed, Now, TransitionActor.Agent, "helena");

        demand.TransitionTo(DemandStatus.Rework, Now, TransitionActor.Agent, "helena")
            .ShouldBe(DemandStatus.Rework);

        demand.TransitionTo(DemandStatus.InDevelopment, Now, TransitionActor.Agent, "arthur");
        demand.TransitionTo(DemandStatus.Building, Now, TransitionActor.Agent, "arthur");
        demand.TransitionTo(DemandStatus.ReadyForTesting, Now, TransitionActor.Agent, "arthur");
        demand.TransitionTo(DemandStatus.InTesting, Now, TransitionActor.Agent, "helena");
        demand.TransitionTo(DemandStatus.TestFailed, Now, TransitionActor.Agent, "helena");

        demand.TransitionTo(DemandStatus.Rework, Now, TransitionActor.Agent, "helena")
            .ShouldBe(DemandStatus.Blocked);
    }

    // --- Histórico e marcos ------------------------------------------------

    [Fact]
    public void TransitionTo_RegistraHistoricoComOrigemDestinoEAtor()
    {
        var demand = NewDemand();
        demand.Assign(AgentId, Now, TransitionActor.Human, "gestor");

        var registro = demand.StatusHistory.Last();
        registro.FromStatus.ShouldBe(DemandStatus.Created);
        registro.ToStatus.ShouldBe(DemandStatus.Assigned);
        registro.Actor.ShouldBe(TransitionActor.Human);
        registro.ActorId.ShouldBe("gestor");
        registro.OccurredAt.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void TransitionTo_MarcaStartedAtNaPrimeiraAnalise()
    {
        var demand = DemandAt(DemandStatus.Assigned);
        demand.StartedAt.ShouldBeNull();

        demand.TransitionTo(DemandStatus.Analyzing, Now, TransitionActor.Agent, "arthur");

        demand.StartedAt.ShouldBe(Now);
    }

    [Fact]
    public void TransitionTo_GuardaSituacaoAnterior()
    {
        var demand = DemandAt(DemandStatus.Analyzing);

        demand.TransitionTo(DemandStatus.Blocked, Now, TransitionActor.Agent, "arthur");

        demand.PreviousStatus.ShouldBe(DemandStatus.Analyzing);
    }

    [Fact]
    public void AddAnalysis_RejeitaAnaliseDeOutraDemanda()
    {
        var demand = NewDemand();
        var outra = NewAnalysis(Guid.CreateVersion7());

        Should.Throw<ArgumentException>(() => demand.AddAnalysis(outra));
    }
}
