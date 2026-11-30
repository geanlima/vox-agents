using VoxAgents.Domain.Abstractions;

namespace VoxAgents.Domain.Demands;

/// <summary>
/// Unidade de trabalho da plataforma.
///
/// Toda mudança de situação passa por <see cref="TransitionTo"/>: é o único
/// caminho. Isso garante que a tabela de transições, o histórico e o limite de
/// retrabalho sejam aplicados sempre, e não apenas quando o chamador se lembrar.
/// </summary>
public sealed class Demand
{
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 20_000;
    public const int AcceptanceCriteriaMaxLength = 20_000;
    public const int ExternalIdMaxLength = 100;
    public const int BranchMaxLength = 200;
    public const int DefaultMaxAutomaticReworkCycles = 3;

    private readonly List<DemandStatusHistory> _statusHistory = [];
    private readonly List<DemandAnalysis> _analyses = [];

    private Demand()
    {
        // Construtor para materialização pelo EF Core.
    }

    public Guid Id { get; private set; }

    /// <summary>Identificador no sistema de origem (Jira, Azure DevOps, planilha).</summary>
    public string? ExternalId { get; private set; }

    public Guid ProjectId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public DemandType Type { get; private set; }

    public DemandPriority Priority { get; private set; }

    /// <summary>
    /// Começa em <see cref="DemandComplexity.Unknown"/> e só muda quando uma
    /// análise a fundamenta.
    /// </summary>
    public DemandComplexity Complexity { get; private set; }

    public string? AcceptanceCriteria { get; private set; }

    public DemandStatus Status { get; private set; }

    /// <summary>Situação imediatamente anterior. Usada ao retomar de bloqueio ou pausa.</summary>
    public DemandStatus? PreviousStatus { get; private set; }

    public Guid? DeveloperAgentId { get; private set; }

    public Guid? TesterAgentId { get; private set; }

    public Guid? TechLeadAgentId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset? DueAt { get; private set; }

    public string? Branch { get; private set; }

    /// <summary>Workspace isolado da demanda. Fora do repositório da plataforma (ADR-009).</summary>
    public string? WorkspacePath { get; private set; }

    /// <summary>
    /// Aprovação humana do desenvolvimento. Pré-condição de conclusão, verificada
    /// em <see cref="Complete"/>.
    /// </summary>
    public bool IsApproved { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public string? ApprovedBy { get; private set; }

    /// <summary>Ciclos de retrabalho já consumidos.</summary>
    public int ReworkCycles { get; private set; }

    /// <summary>
    /// Limite de ciclos automáticos antes de exigir intervenção humana.
    /// Configurável por demanda, com o padrão da especificação.
    /// </summary>
    public int MaxAutomaticReworkCycles { get; private set; } = DefaultMaxAutomaticReworkCycles;

    public IReadOnlyCollection<DemandStatusHistory> StatusHistory => _statusHistory;

    public IReadOnlyCollection<DemandAnalysis> Analyses => _analyses;

    /// <summary>True se existe pelo menos uma análise técnica persistida.</summary>
    public bool HasAnalysis => _analyses.Count > 0;

    public static Demand Create(
        Guid projectId,
        string title,
        string description,
        DemandType type,
        DemandPriority priority,
        DateTimeOffset createdAt,
        string? acceptanceCriteria = null,
        string? externalId = null,
        DateTimeOffset? dueAt = null,
        int? maxAutomaticReworkCycles = null)
    {
        if (projectId == Guid.Empty)
        {
            throw new ArgumentException("ProjectId é obrigatório.", nameof(projectId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        if (title.Length > TitleMaxLength)
        {
            throw new ArgumentException($"Title excede {TitleMaxLength} caracteres.", nameof(title));
        }

        if (description.Length > DescriptionMaxLength)
        {
            throw new ArgumentException(
                $"Description excede {DescriptionMaxLength} caracteres.", nameof(description));
        }

        if (maxAutomaticReworkCycles is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxAutomaticReworkCycles), "O limite de retrabalho não pode ser negativo.");
        }

        var demand = new Demand
        {
            Id = Guid.CreateVersion7(),
            ProjectId = projectId,
            Title = title.Trim(),
            Description = description,
            Type = type,
            Priority = priority,
            Complexity = DemandComplexity.Unknown,
            AcceptanceCriteria = acceptanceCriteria,
            ExternalId = string.IsNullOrWhiteSpace(externalId) ? null : externalId.Trim(),
            Status = DemandStatus.Created,
            CreatedAt = createdAt.ToUniversalTime(),
            DueAt = dueAt?.ToUniversalTime(),
            MaxAutomaticReworkCycles = maxAutomaticReworkCycles ?? DefaultMaxAutomaticReworkCycles
        };

        demand._statusHistory.Add(DemandStatusHistory.Create(
            demand.Id, null, DemandStatus.Created, createdAt,
            TransitionActor.Human, null, "Demanda cadastrada."));

        return demand;
    }

    /// <summary>
    /// Atribui os responsáveis e move a demanda para <see cref="DemandStatus.Assigned"/>.
    /// O agente desenvolvedor é obrigatório; tester e tech lead são opcionais nesta
    /// sprint, porque Helena e Victor ainda não existem.
    /// </summary>
    public void Assign(
        Guid developerAgentId,
        DateTimeOffset at,
        TransitionActor actor,
        string? actorId,
        Guid? testerAgentId = null,
        Guid? techLeadAgentId = null)
    {
        if (developerAgentId == Guid.Empty)
        {
            throw new ArgumentException("DeveloperAgentId é obrigatório.", nameof(developerAgentId));
        }

        DeveloperAgentId = developerAgentId;
        TesterAgentId = testerAgentId;
        TechLeadAgentId = techLeadAgentId;

        TransitionTo(DemandStatus.Assigned, at, actor, actorId, "Demanda atribuída.");
    }

    /// <summary>
    /// Registra a aprovação humana e move de <see cref="DemandStatus.AwaitingApproval"/>
    /// para <see cref="DemandStatus.Approved"/>.
    ///
    /// Só um humano aprova. Um agente que chame isto recebe exceção: é a defesa
    /// contra autoaprovação (especificação, item 18, regra 15).
    /// </summary>
    public void RegisterApproval(DateTimeOffset at, string approvedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(approvedBy);

        if (Status != DemandStatus.AwaitingApproval)
        {
            throw new InvalidDemandTransitionException(
                Status,
                DemandStatus.Approved,
                "A aprovação só pode ser registrada quando a demanda está em 'AwaitingApproval'.");
        }

        if (!HasAnalysis)
        {
            throw new DemandCompletionNotAllowedException(
                "Não há análise técnica persistida para aprovar.");
        }

        IsApproved = true;
        ApprovedAt = at.ToUniversalTime();
        ApprovedBy = approvedBy.Trim();

        TransitionTo(DemandStatus.Approved, at, TransitionActor.Human, approvedBy,
            "Desenvolvimento aprovado pelo gestor.");
    }

    /// <summary>
    /// Conclui a demanda. Exige homologação humana, análise persistida e aprovação
    /// registrada: uma demanda nunca se conclui sozinha (especificação, item 10).
    /// </summary>
    public void Complete(DateTimeOffset at, string homologatedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(homologatedBy);

        if (!HasAnalysis)
        {
            throw new DemandCompletionNotAllowedException(
                "Não há análise técnica persistida.");
        }

        if (!IsApproved)
        {
            throw new DemandCompletionNotAllowedException(
                "O desenvolvimento não teve aprovação humana registrada.");
        }

        // A tabela de transições cuida da origem: só ReadyForHomologation chega aqui.
        TransitionTo(DemandStatus.Completed, at, TransitionActor.Human, homologatedBy,
            "Homologação concluída.");

        CompletedAt = at.ToUniversalTime();
    }

    /// <summary>Define a complexidade. Só uma análise deve chamar isto.</summary>
    public void SetComplexity(DemandComplexity complexity)
    {
        Complexity = complexity;
    }

    /// <summary>Registra a branch e o workspace criados para a demanda.</summary>
    public void SetWorkingContext(string? branch, string? workspacePath)
    {
        if (branch is not null && branch.Length > BranchMaxLength)
        {
            throw new ArgumentException($"Branch excede {BranchMaxLength} caracteres.", nameof(branch));
        }

        Branch = string.IsNullOrWhiteSpace(branch) ? null : branch.Trim();
        WorkspacePath = string.IsNullOrWhiteSpace(workspacePath) ? null : workspacePath.Trim();
    }

    /// <summary>Anexa uma análise técnica produzida por um agente.</summary>
    public void AddAnalysis(DemandAnalysis analysis)
    {
        ArgumentNullException.ThrowIfNull(analysis);

        if (analysis.DemandId != Id)
        {
            throw new ArgumentException(
                "A análise pertence a outra demanda.", nameof(analysis));
        }

        _analyses.Add(analysis);
    }

    /// <summary>
    /// Único caminho para mudar de situação.
    ///
    /// Aplica, nesta ordem: a tabela de transições, o limite de ciclos automáticos
    /// de retrabalho, o registro no histórico e os marcos de tempo.
    /// </summary>
    /// <returns>A situação efetivamente alcançada. Difere de
    /// <paramref name="to"/> quando o limite de retrabalho desvia para
    /// <see cref="DemandStatus.Blocked"/>.</returns>
    public DemandStatus TransitionTo(
        DemandStatus to,
        DateTimeOffset at,
        TransitionActor actor,
        string? actorId,
        string? reason = null,
        Guid? executionId = null)
    {
        DemandStatusMachine.EnsureValidTransition(Status, to);

        // Autoridade é verificada depois da validade e antes de qualquer efeito:
        // a transição pode ser possível e ainda assim não ser desta pessoa.
        if (DemandStatusMachine.RequiresHumanActor(to) && actor != TransitionActor.Human)
        {
            throw new TransitionRequiresHumanActorException(to, actor);
        }

        var effectiveTo = to;
        var effectiveReason = reason;

        if (to == DemandStatus.Rework)
        {
            ReworkCycles++;

            // Limite excedido por um agente: a plataforma para e pede um humano.
            // Um humano pode devolver para retrabalho quantas vezes quiser.
            if (actor == TransitionActor.Agent && ReworkCycles > MaxAutomaticReworkCycles)
            {
                effectiveTo = DemandStatus.Blocked;
                effectiveReason =
                    $"Limite de {MaxAutomaticReworkCycles} ciclos automáticos de retrabalho excedido " +
                    $"({ReworkCycles} tentativas). Intervenção humana necessária. " +
                    $"Motivo original: {reason ?? "não informado"}";

                DemandStatusMachine.EnsureValidTransition(Status, effectiveTo);
            }
        }

        var from = Status;
        PreviousStatus = from;
        Status = effectiveTo;

        if (StartedAt is null && effectiveTo == DemandStatus.Analyzing)
        {
            StartedAt = at.ToUniversalTime();
        }

        _statusHistory.Add(DemandStatusHistory.Create(
            Id, from, effectiveTo, at, actor, actorId, effectiveReason, executionId));

        return effectiveTo;
    }
}
