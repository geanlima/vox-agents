using VoxAgents.Domain.Abstractions;

namespace VoxAgents.Domain.Agents;

/// <summary>
/// Profissional virtual persistente.
///
/// ADR-018: um agente é <b>configuração</b>, não código. Não existe
/// <c>ArthurAgent : Agent</c>. Arthur, Helena e Victor são linhas desta tabela
/// com instruções, competências, ferramentas, permissões e modelo diferentes, e
/// rodam no mesmo motor. Cadastrar um novo profissional não exige compilar nada.
/// </summary>
public sealed class Agent
{
    public const int NameMaxLength = 120;
    public const int ProfessionalNameMaxLength = 160;
    public const int RoleMaxLength = 120;
    public const int DepartmentMaxLength = 120;
    public const int DescriptionMaxLength = 4000;
    public const int PersonalityMaxLength = 4000;
    public const int LanguageMaxLength = 16;

    private readonly List<AgentSkill> _skills = [];
    private readonly List<AgentPermission> _permissions = [];

    private Agent()
    {
        // Construtor para materialização pelo EF Core.
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>Nome profissional exibido, por exemplo "Arthur — Desenvolvedor PowerBuilder Sênior".</summary>
    public string ProfessionalName { get; private set; } = string.Empty;

    public string Role { get; private set; } = string.Empty;

    public string? Department { get; private set; }

    public AgentSeniority Seniority { get; private set; }

    public string? Description { get; private set; }

    /// <summary>Personalidade profissional: como o agente se comunica e decide.</summary>
    public string? Personality { get; private set; }

    /// <summary>Código de idioma, por exemplo "pt-BR".</summary>
    public string Language { get; private set; } = "pt-BR";

    public AgentOperationalStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? LastActivityAt { get; private set; }

    /// <summary>Configuração operacional: instruções, limites de execução e orçamento.</summary>
    public AgentConfiguration Configuration { get; private set; } = null!;

    /// <summary>Provedor e modelos. Cada agente pode usar um provedor diferente.</summary>
    public AgentModelConfiguration ModelConfiguration { get; private set; } = null!;

    public IReadOnlyCollection<AgentSkill> Skills => _skills;

    public IReadOnlyCollection<AgentPermission> Permissions => _permissions;

    // --- Indicadores -------------------------------------------------------
    // Contadores de fatos, incrementados por eventos reais. Médias de tempo e
    // precisão de estimativa são derivadas de AgentExecution e DemandEstimate na
    // Sprint 04: guardá-las aqui como campo abriria espaço para número inventado.

    public int DemandsReceived { get; private set; }

    public int DemandsCompleted { get; private set; }

    public int DemandsCancelled { get; private set; }

    public int DemandsBlocked { get; private set; }

    public int DemandsRejectedByTester { get; private set; }

    /// <summary>
    /// Taxa de aprovação. Nula enquanto não houver nenhuma demanda resolvida:
    /// um agente sem histórico não tem 0% nem 100% de aprovação — não tem taxa.
    /// </summary>
    public decimal? ApprovalRate
    {
        get
        {
            var resolved = DemandsCompleted + DemandsRejectedByTester;
            return resolved == 0 ? null : Math.Round((decimal)DemandsCompleted / resolved, 4);
        }
    }

    /// <summary>Taxa de retrabalho. Nula sem histórico, pelo mesmo motivo.</summary>
    public decimal? ReworkRate
    {
        get
        {
            var resolved = DemandsCompleted + DemandsRejectedByTester;
            return resolved == 0 ? null : Math.Round((decimal)DemandsRejectedByTester / resolved, 4);
        }
    }

    public static Agent Create(
        string name,
        string professionalName,
        string role,
        AgentSeniority seniority,
        AgentConfiguration configuration,
        AgentModelConfiguration modelConfiguration,
        DateTimeOffset createdAt,
        string? department = null,
        string? description = null,
        string? personality = null,
        string language = "pt-BR")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(professionalName);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(modelConfiguration);

        EnsureMaxLength(name, NameMaxLength, nameof(name));
        EnsureMaxLength(professionalName, ProfessionalNameMaxLength, nameof(professionalName));
        EnsureMaxLength(role, RoleMaxLength, nameof(role));

        return new Agent
        {
            Id = Guid.CreateVersion7(),
            Name = name.Trim(),
            ProfessionalName = professionalName.Trim(),
            Role = role.Trim(),
            Department = string.IsNullOrWhiteSpace(department) ? null : department.Trim(),
            Seniority = seniority,
            Description = description,
            Personality = personality,
            Language = string.IsNullOrWhiteSpace(language) ? "pt-BR" : language.Trim(),
            // Um agente nasce offline. Ficar disponível é um ato explícito.
            Status = AgentOperationalStatus.Offline,
            CreatedAt = createdAt.ToUniversalTime(),
            Configuration = configuration,
            ModelConfiguration = modelConfiguration
        };
    }

    public void AddSkill(AgentSkill skill)
    {
        ArgumentNullException.ThrowIfNull(skill);

        if (_skills.Any(s => string.Equals(s.Name, skill.Name, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _skills.Add(skill);
    }

    /// <summary>
    /// Concede uma permissão.
    ///
    /// Só o gestor humano chama isto, pela API. Não existe ferramenta que conceda
    /// permissão, e por isso nenhum agente — Victor incluído — consegue ampliar as
    /// próprias permissões ou as de outro.
    /// </summary>
    public void GrantPermission(AgentPermissionKind kind, DateTimeOffset grantedAt, string grantedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantedBy);

        if (_permissions.Any(p => p.Kind == kind))
        {
            return;
        }

        _permissions.Add(AgentPermission.Create(Id, kind, grantedAt, grantedBy));
    }

    public void RevokePermission(AgentPermissionKind kind)
    {
        _permissions.RemoveAll(p => p.Kind == kind);
    }

    public bool HasPermission(AgentPermissionKind kind) => _permissions.Any(p => p.Kind == kind);

    /// <summary>True se o agente tem alguma permissão de escrita concedida.</summary>
    public bool HasAnyWritePermission =>
        _permissions.Any(p => AgentPermissions.IsWriteOperation(p.Kind));

    /// <summary>
    /// Atualiza a situação operacional. Deve refletir o que o agente está
    /// realmente fazendo.
    /// </summary>
    public void SetStatus(AgentOperationalStatus status, DateTimeOffset at)
    {
        if (Status == AgentOperationalStatus.Disabled && status != AgentOperationalStatus.Offline)
        {
            throw new AgentDisabledException(Id);
        }

        Status = status;
        LastActivityAt = at.ToUniversalTime();
    }

    public void Disable(DateTimeOffset at)
    {
        Status = AgentOperationalStatus.Disabled;
        LastActivityAt = at.ToUniversalTime();
    }

    public void Enable(DateTimeOffset at)
    {
        Status = AgentOperationalStatus.Offline;
        LastActivityAt = at.ToUniversalTime();
    }

    public void RegisterDemandReceived() => DemandsReceived++;

    public void RegisterDemandCompleted() => DemandsCompleted++;

    public void RegisterDemandCancelled() => DemandsCancelled++;

    public void RegisterDemandBlocked() => DemandsBlocked++;

    public void RegisterTesterRejection() => DemandsRejectedByTester++;

    private static void EnsureMaxLength(string value, int maxLength, string paramName)
    {
        if (value.Length > maxLength)
        {
            throw new ArgumentException($"Excede {maxLength} caracteres.", paramName);
        }
    }
}

/// <summary>Tentativa de operar um agente desativado.</summary>
public sealed class AgentDisabledException(Guid agentId)
    : DomainException($"O agente {agentId} está desativado e precisa ser reativado antes de operar.");
