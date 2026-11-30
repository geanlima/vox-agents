using FluentValidation;
using VoxAgents.Domain.Demands;

namespace VoxAgents.Application.Demands;

public sealed record CreateDemandRequest(
    Guid ProjectId,
    string Title,
    string Description,
    DemandType Type,
    DemandPriority Priority,
    string? AcceptanceCriteria = null,
    string? ExternalId = null,
    DateTimeOffset? DueAt = null,
    int? MaxAutomaticReworkCycles = null);

public sealed record AssignDemandRequest(
    Guid DeveloperAgentId,
    Guid? TesterAgentId = null,
    Guid? TechLeadAgentId = null);

/// <summary>
/// Pedido de transição de situação.
///
/// Não existe um endpoint por transição: a máquina de estados é a autoridade, e
/// um verbo por transição duplicaria a tabela na superfície HTTP.
/// </summary>
public sealed record ChangeDemandStatusRequest(
    DemandStatus ToStatus,
    TransitionActor Actor,
    string? ActorId = null,
    string? Reason = null,
    Guid? ExecutionId = null);

public sealed record ApproveDemandRequest(string? Reason = null);

public sealed record CompleteDemandRequest(string? Reason = null);

public sealed record DemandStatusHistoryResponse(
    long Id,
    DemandStatus? FromStatus,
    DemandStatus ToStatus,
    DateTimeOffset OccurredAt,
    TransitionActor Actor,
    string? ActorId,
    string? Reason,
    Guid? ExecutionId);

public sealed record DemandResponse(
    Guid Id,
    string? ExternalId,
    Guid ProjectId,
    string Title,
    string Description,
    DemandType Type,
    DemandPriority Priority,
    DemandComplexity Complexity,
    string? AcceptanceCriteria,
    DemandStatus Status,
    DemandStatus? PreviousStatus,
    Guid? DeveloperAgentId,
    Guid? TesterAgentId,
    Guid? TechLeadAgentId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? DueAt,
    string? Branch,
    string? WorkspacePath,
    bool IsApproved,
    DateTimeOffset? ApprovedAt,
    string? ApprovedBy,
    int ReworkCycles,
    int MaxAutomaticReworkCycles,
    bool HasAnalysis,

    // AllowedTransitions: transições possíveis a partir da situação atual.
    // Devolvida para que a interface mostre apenas o que é válido, em vez de
    // oferecer uma ação que a API vai recusar com 409.
    IReadOnlyList<DemandStatus> AllowedTransitions);

internal sealed class CreateDemandRequestValidator : AbstractValidator<CreateDemandRequest>
{
    public CreateDemandRequestValidator()
    {
        RuleFor(x => x.ProjectId).NotEmpty();
        RuleFor(x => x.Title).NotEmpty().MaximumLength(Demand.TitleMaxLength);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(Demand.DescriptionMaxLength);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Priority).IsInEnum();
        RuleFor(x => x.AcceptanceCriteria).MaximumLength(Demand.AcceptanceCriteriaMaxLength);
        RuleFor(x => x.ExternalId).MaximumLength(Demand.ExternalIdMaxLength);

        RuleFor(x => x.MaxAutomaticReworkCycles)
            .GreaterThanOrEqualTo(0)
            .When(x => x.MaxAutomaticReworkCycles.HasValue)
            .WithMessage("Zero é válido e significa que todo retrabalho exige intervenção humana.");
    }
}

internal sealed class AssignDemandRequestValidator : AbstractValidator<AssignDemandRequest>
{
    public AssignDemandRequestValidator()
    {
        RuleFor(x => x.DeveloperAgentId).NotEmpty();

        RuleFor(x => x.TesterAgentId)
            .Must((request, tester) => tester != request.DeveloperAgentId)
            .When(x => x.TesterAgentId.HasValue)
            .WithMessage(
                "O tester não pode ser o mesmo agente que desenvolve: a validação precisa ser independente.");
    }
}

internal sealed class ChangeDemandStatusRequestValidator : AbstractValidator<ChangeDemandStatusRequest>
{
    public ChangeDemandStatusRequestValidator()
    {
        RuleFor(x => x.ToStatus).IsInEnum();
        RuleFor(x => x.Actor).IsInEnum();
        RuleFor(x => x.Reason).MaximumLength(DemandStatusHistory.ReasonMaxLength);
        RuleFor(x => x.ActorId).MaximumLength(DemandStatusHistory.ActorIdMaxLength);

        RuleFor(x => x.ActorId)
            .NotEmpty()
            .When(x => x.Actor != TransitionActor.System)
            .WithMessage("ActorId é obrigatório quando a transição é provocada por um humano ou por um agente.");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .When(x => x.ToStatus is DemandStatus.Blocked or DemandStatus.Cancelled
                       or DemandStatus.TestFailed or DemandStatus.ReviewFailed
                       or DemandStatus.BuildFailed)
            .WithMessage("Bloqueio, cancelamento e reprovação exigem motivo registrado.");
    }
}
