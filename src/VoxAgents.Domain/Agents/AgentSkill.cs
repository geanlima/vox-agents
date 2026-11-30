namespace VoxAgents.Domain.Agents;

/// <summary>
/// Especialidade técnica de um agente, por exemplo "PowerBuilder" ou "PL/SQL".
///
/// <see cref="ProficiencyLevel"/> é informativo: serve para o Victor escolher a
/// quem atribuir uma demanda (Sprint 04), não para o agente se autoavaliar.
/// </summary>
public sealed class AgentSkill
{
    public const int NameMaxLength = 120;
    public const int CategoryMaxLength = 80;

    private AgentSkill()
    {
        // Construtor para materialização pelo EF Core.
    }

    public Guid Id { get; private set; }

    public Guid AgentId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>Agrupamento, por exemplo "Linguagem", "Banco de dados", "Processo".</summary>
    public string? Category { get; private set; }

    /// <summary>1 a 5. Declarado pelo gestor no cadastro.</summary>
    public int ProficiencyLevel { get; private set; }

    public static AgentSkill Create(Guid agentId, string name, int proficiencyLevel, string? category = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (name.Length > NameMaxLength)
        {
            throw new ArgumentException($"Name excede {NameMaxLength} caracteres.", nameof(name));
        }

        if (proficiencyLevel is < 1 or > 5)
        {
            throw new ArgumentOutOfRangeException(
                nameof(proficiencyLevel), proficiencyLevel, "A proficiência deve estar entre 1 e 5.");
        }

        return new AgentSkill
        {
            Id = Guid.CreateVersion7(),
            AgentId = agentId,
            Name = name.Trim(),
            Category = string.IsNullOrWhiteSpace(category) ? null : category.Trim(),
            ProficiencyLevel = proficiencyLevel
        };
    }
}
