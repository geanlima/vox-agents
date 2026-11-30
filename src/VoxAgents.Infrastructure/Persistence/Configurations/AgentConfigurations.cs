using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VoxAgents.Domain.Agents;

namespace VoxAgents.Infrastructure.Persistence.Configurations;

/// <summary>
/// Mapeamento do agregado Agent.
///
/// Chaves Guid com <c>ValueGeneratedNever</c>: o identificador é gerado no domínio
/// com <see cref="Guid.CreateVersion7"/>, que é ordenável por tempo e dá
/// localidade de índice. Deixar o banco gerar tiraria do domínio a capacidade de
/// montar um agregado completo antes de salvar.
/// </summary>
internal sealed class AgentEntityConfiguration : IEntityTypeConfiguration<Agent>
{
    public void Configure(EntityTypeBuilder<Agent> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("agent");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Name).HasMaxLength(Agent.NameMaxLength).IsRequired();
        builder.Property(x => x.ProfessionalName)
            .HasMaxLength(Agent.ProfessionalNameMaxLength).IsRequired();
        builder.Property(x => x.Role).HasMaxLength(Agent.RoleMaxLength).IsRequired();
        builder.Property(x => x.Department).HasMaxLength(Agent.DepartmentMaxLength);
        builder.Property(x => x.Description).HasMaxLength(Agent.DescriptionMaxLength);
        builder.Property(x => x.Personality).HasMaxLength(Agent.PersonalityMaxLength);
        builder.Property(x => x.Language).HasMaxLength(Agent.LanguageMaxLength).IsRequired();

        builder.Property(x => x.Seniority).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();

        builder.Property(x => x.CreatedAt).IsRequired();

        builder.Property(x => x.DemandsReceived).IsRequired();
        builder.Property(x => x.DemandsCompleted).IsRequired();
        builder.Property(x => x.DemandsCancelled).IsRequired();
        builder.Property(x => x.DemandsBlocked).IsRequired();
        builder.Property(x => x.DemandsRejectedByTester).IsRequired();

        // Taxas são calculadas, nunca persistidas: um número derivado guardado em
        // coluna é um número que pode divergir do fato que o originou.
        builder.Ignore(x => x.ApprovalRate);
        builder.Ignore(x => x.ReworkRate);
        builder.Ignore(x => x.HasAnyWritePermission);

        builder.HasOne(x => x.Configuration)
            .WithOne()
            .HasForeignKey<AgentConfiguration>(x => x.AgentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.ModelConfiguration)
            .WithOne()
            .HasForeignKey<AgentModelConfiguration>(x => x.AgentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(x => x.Skills)
            .WithOne()
            .HasForeignKey(x => x.AgentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(x => x.Permissions)
            .WithOne()
            .HasForeignKey(x => x.AgentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.Skills).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(x => x.Permissions).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.Name).IsUnique().HasDatabaseName("ux_agent_name");
        builder.HasIndex(x => x.Status).HasDatabaseName("ix_agent_status");
    }
}

internal sealed class AgentConfigurationEntityConfiguration : IEntityTypeConfiguration<AgentConfiguration>
{
    public void Configure(EntityTypeBuilder<AgentConfiguration> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("agent_configuration");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.SystemInstructions)
            .HasMaxLength(AgentConfiguration.SystemInstructionsMaxLength).IsRequired();

        builder.Property(x => x.MaxConcurrentAssignments).IsRequired();
        builder.Property(x => x.MaxIterationsPerExecution).IsRequired();
        builder.Property(x => x.MaxModelCallsPerDemand).IsRequired();
        builder.Property(x => x.MaxTokensPerDemand);

        // 19,6 cobre custos em dólar com precisão de centésimo de centavo, que é a
        // granularidade em que provedores cobram tokens.
        builder.Property(x => x.MaxCostPerDemand).HasPrecision(19, 6);
        builder.Property(x => x.CostCurrency).HasMaxLength(3).IsRequired();

        builder.Property(x => x.ExecutionTimeout).IsRequired();
        builder.Property(x => x.ToolTimeout).IsRequired();

        builder.HasIndex(x => x.AgentId).IsUnique().HasDatabaseName("ux_agent_configuration_agent");
    }
}

internal sealed class AgentModelConfigurationEntityConfiguration
    : IEntityTypeConfiguration<AgentModelConfiguration>
{
    public void Configure(EntityTypeBuilder<AgentModelConfiguration> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("agent_model_configuration");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Provider).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.PrimaryModelId)
            .HasMaxLength(AgentModelConfiguration.ModelIdMaxLength).IsRequired();
        builder.Property(x => x.FallbackModelId).HasMaxLength(AgentModelConfiguration.ModelIdMaxLength);
        builder.Property(x => x.ReasoningEffort).HasMaxLength(16);
        builder.Property(x => x.MaxOutputTokens).IsRequired();
        builder.Property(x => x.MaxContextTokens);

        builder.HasIndex(x => x.AgentId).IsUnique()
            .HasDatabaseName("ux_agent_model_configuration_agent");
    }
}

internal sealed class AgentSkillEntityConfiguration : IEntityTypeConfiguration<AgentSkill>
{
    public void Configure(EntityTypeBuilder<AgentSkill> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("agent_skill");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Name).HasMaxLength(AgentSkill.NameMaxLength).IsRequired();
        builder.Property(x => x.Category).HasMaxLength(AgentSkill.CategoryMaxLength);
        builder.Property(x => x.ProficiencyLevel).IsRequired();

        builder.HasIndex(x => new { x.AgentId, x.Name }).IsUnique()
            .HasDatabaseName("ux_agent_skill_agent_name");
    }
}

internal sealed class AgentPermissionEntityConfiguration : IEntityTypeConfiguration<AgentPermission>
{
    public void Configure(EntityTypeBuilder<AgentPermission> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("agent_permission");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(48).IsRequired();
        builder.Property(x => x.GrantedAt).IsRequired();
        builder.Property(x => x.GrantedBy)
            .HasMaxLength(AgentPermission.GrantedByMaxLength).IsRequired();

        // Derivada da classificação do enum, não armazenada: duplicar a regra em
        // coluna permitiria que banco e código discordassem sobre o que é escrita.
        builder.Ignore(x => x.IsWriteOperation);

        // Uma permissão por tipo e por agente. O índice único é a barreira final
        // contra concessão duplicada por condição de corrida.
        builder.HasIndex(x => new { x.AgentId, x.Kind }).IsUnique()
            .HasDatabaseName("ux_agent_permission_agent_kind");
    }
}
