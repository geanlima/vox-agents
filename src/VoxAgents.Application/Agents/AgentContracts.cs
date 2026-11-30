using FluentValidation;
using VoxAgents.Domain.Agents;

namespace VoxAgents.Application.Agents;

/// <summary>Competência técnica declarada no cadastro.</summary>
public sealed record AgentSkillRequest(string Name, int ProficiencyLevel, string? Category);

/// <summary>
/// Cadastro de um profissional virtual.
///
/// Não há tipo específico por agente (ADR-018): Arthur, Helena e Victor são três
/// requisições diferentes para este mesmo contrato.
/// </summary>
public sealed record CreateAgentRequest(
    string Name,
    string ProfessionalName,
    string Role,
    AgentSeniority Seniority,
    string SystemInstructions,
    AiProviderKind Provider,
    string PrimaryModelId,
    string? FallbackModelId = null,
    string? ReasoningEffort = null,
    int? MaxOutputTokens = null,
    int? MaxContextTokens = null,
    string? Department = null,
    string? Description = null,
    string? Personality = null,
    string Language = "pt-BR",
    int? MaxConcurrentAssignments = null,
    int? MaxIterationsPerExecution = null,
    int? MaxModelCallsPerDemand = null,
    long? MaxTokensPerDemand = null,
    decimal? MaxCostPerDemand = null,
    string CostCurrency = "USD",
    IReadOnlyList<AgentSkillRequest>? Skills = null,
    IReadOnlyList<AgentPermissionKind>? Permissions = null);

public sealed record GrantPermissionRequest(AgentPermissionKind Kind);

public sealed record AgentSkillResponse(string Name, int ProficiencyLevel, string? Category);

public sealed record AgentPermissionResponse(
    AgentPermissionKind Kind,
    bool IsWriteOperation,
    DateTimeOffset GrantedAt,
    string GrantedBy);

public sealed record AgentModelResponse(
    AiProviderKind Provider,
    string PrimaryModelId,
    string? FallbackModelId,
    string? ReasoningEffort,
    int MaxOutputTokens,
    int? MaxContextTokens);

public sealed record AgentLimitsResponse(
    int MaxConcurrentAssignments,
    int MaxIterationsPerExecution,
    int MaxModelCallsPerDemand,
    long? MaxTokensPerDemand,
    decimal? MaxCostPerDemand,
    string CostCurrency);

/// <summary>
/// Indicadores de um agente. As taxas são nulas enquanto não houver demanda
/// resolvida: um agente sem histórico não tem taxa, e devolver 0 seria inventar
/// um número (ADR-020).
/// </summary>
public sealed record AgentIndicatorsResponse(
    int DemandsReceived,
    int DemandsCompleted,
    int DemandsCancelled,
    int DemandsBlocked,
    int DemandsRejectedByTester,
    decimal? ApprovalRate,
    decimal? ReworkRate);

public sealed record AgentResponse(
    Guid Id,
    string Name,
    string ProfessionalName,
    string Role,
    string? Department,
    AgentSeniority Seniority,
    string? Description,
    string? Personality,
    string Language,
    AgentOperationalStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastActivityAt,
    AgentModelResponse Model,
    AgentLimitsResponse Limits,
    AgentIndicatorsResponse Indicators,
    IReadOnlyList<AgentSkillResponse> Skills,
    IReadOnlyList<AgentPermissionResponse> Permissions);

internal sealed class AgentSkillRequestValidator : AbstractValidator<AgentSkillRequest>
{
    public AgentSkillRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(AgentSkill.NameMaxLength);
        RuleFor(x => x.ProficiencyLevel).InclusiveBetween(1, 5);
        RuleFor(x => x.Category).MaximumLength(AgentSkill.CategoryMaxLength);
    }
}

internal sealed class CreateAgentRequestValidator : AbstractValidator<CreateAgentRequest>
{
    public CreateAgentRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Agent.NameMaxLength);
        RuleFor(x => x.ProfessionalName).NotEmpty().MaximumLength(Agent.ProfessionalNameMaxLength);
        RuleFor(x => x.Role).NotEmpty().MaximumLength(Agent.RoleMaxLength);
        RuleFor(x => x.Seniority).IsInEnum();

        RuleFor(x => x.SystemInstructions)
            .NotEmpty()
            .MaximumLength(AgentConfiguration.SystemInstructionsMaxLength)
            .WithMessage("As instruções de sistema definem o profissional e são obrigatórias.");

        RuleFor(x => x.Provider).IsInEnum();
        RuleFor(x => x.PrimaryModelId)
            .NotEmpty().MaximumLength(AgentModelConfiguration.ModelIdMaxLength);
        RuleFor(x => x.FallbackModelId).MaximumLength(AgentModelConfiguration.ModelIdMaxLength);

        RuleFor(x => x.ReasoningEffort)
            .Must(effort => effort is null
                            || new[] { "low", "medium", "high", "xhigh", "max" }
                                .Contains(effort, StringComparer.OrdinalIgnoreCase))
            .WithMessage("ReasoningEffort aceita: low, medium, high, xhigh, max.");

        RuleFor(x => x.MaxOutputTokens).GreaterThan(0).When(x => x.MaxOutputTokens.HasValue);
        RuleFor(x => x.MaxContextTokens).GreaterThan(0).When(x => x.MaxContextTokens.HasValue);
        RuleFor(x => x.MaxConcurrentAssignments).GreaterThan(0).When(x => x.MaxConcurrentAssignments.HasValue);
        RuleFor(x => x.MaxIterationsPerExecution).GreaterThan(0).When(x => x.MaxIterationsPerExecution.HasValue);
        RuleFor(x => x.MaxModelCallsPerDemand).GreaterThan(0).When(x => x.MaxModelCallsPerDemand.HasValue);
        RuleFor(x => x.MaxTokensPerDemand).GreaterThan(0).When(x => x.MaxTokensPerDemand.HasValue);
        RuleFor(x => x.MaxCostPerDemand).GreaterThan(0).When(x => x.MaxCostPerDemand.HasValue);

        RuleFor(x => x.CostCurrency).NotEmpty().Length(3)
            .WithMessage("CostCurrency usa o código ISO de três letras, por exemplo USD ou BRL.");

        RuleFor(x => x.Department).MaximumLength(Agent.DepartmentMaxLength);
        RuleFor(x => x.Description).MaximumLength(Agent.DescriptionMaxLength);
        RuleFor(x => x.Personality).MaximumLength(Agent.PersonalityMaxLength);
        RuleFor(x => x.Language).NotEmpty().MaximumLength(Agent.LanguageMaxLength);

        RuleForEach(x => x.Skills).SetValidator(new AgentSkillRequestValidator());
        RuleForEach(x => x.Permissions).IsInEnum();
    }
}

internal sealed class GrantPermissionRequestValidator : AbstractValidator<GrantPermissionRequest>
{
    public GrantPermissionRequestValidator()
    {
        RuleFor(x => x.Kind).IsInEnum();
    }
}
