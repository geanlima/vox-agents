using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VoxAgents.Domain.Costs;
using VoxAgents.Domain.Executions;

namespace VoxAgents.Infrastructure.Persistence.Configurations;

internal sealed class AgentExecutionEntityConfiguration : IEntityTypeConfiguration<AgentExecution>
{
    public void Configure(EntityTypeBuilder<AgentExecution> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("agent_execution");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Objective)
            .HasMaxLength(AgentExecution.ObjectiveMaxLength).IsRequired();
        builder.Property(x => x.FailureReason).HasMaxLength(AgentExecution.FailureReasonMaxLength);

        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.IterationCount).IsRequired();
        builder.Property(x => x.ModelCallCount).IsRequired();
        builder.Property(x => x.TotalInputTokens).IsRequired();
        builder.Property(x => x.TotalOutputTokens).IsRequired();
        builder.Property(x => x.TotalCachedInputTokens).IsRequired();
        builder.Property(x => x.TotalEstimatedCost).HasPrecision(19, 6).IsRequired();
        builder.Property(x => x.CostCurrency).HasMaxLength(3).IsRequired();

        // Checkpoint em jsonb: o formato pertence ao motor, mas guardá-lo como
        // jsonb permite inspecionar uma execução travada sem subir a aplicação.
        builder.Property(x => x.CheckpointJson).HasColumnType("jsonb");

        builder.Property(x => x.DeclaredProgress).HasPrecision(5, 4);

        builder.HasMany(x => x.Steps)
            .WithOne()
            .HasForeignKey(x => x.ExecutionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.Steps).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.DemandId).HasDatabaseName("ix_agent_execution_demand");
        builder.HasIndex(x => x.AgentId).HasDatabaseName("ix_agent_execution_agent");

        // Retomada após queda: execuções em Running sem heartbeat recente são as
        // candidatas. Este índice é o que torna essa varredura viável.
        builder.HasIndex(x => new { x.Status, x.LastHeartbeatAt })
            .HasDatabaseName("ix_agent_execution_recovery");
    }
}

internal sealed class AgentExecutionStepEntityConfiguration
    : IEntityTypeConfiguration<AgentExecutionStep>
{
    public void Configure(EntityTypeBuilder<AgentExecutionStep> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("agent_execution_step");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedOnAdd();

        builder.Property(x => x.Sequence).IsRequired();
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.StartedAt).IsRequired();
        builder.Property(x => x.Succeeded).IsRequired();
        builder.Property(x => x.PayloadTruncated).IsRequired();

        builder.Property(x => x.InputPreview).HasMaxLength(AgentExecutionStep.PayloadMaxLength);
        builder.Property(x => x.OutputPreview).HasMaxLength(AgentExecutionStep.PayloadMaxLength);
        builder.Property(x => x.FailureReason).HasMaxLength(AgentExecutionStep.PayloadMaxLength);

        builder.Property(x => x.InputTokens).IsRequired();
        builder.Property(x => x.OutputTokens).IsRequired();
        builder.Property(x => x.EstimatedCost).HasPrecision(19, 6).IsRequired();

        // A sequência é única dentro da execução: dois passos com o mesmo número
        // tornariam a retomada ambígua.
        builder.HasIndex(x => new { x.ExecutionId, x.Sequence }).IsUnique()
            .HasDatabaseName("ux_agent_execution_step_sequence");
    }
}

internal sealed class AgentToolExecutionEntityConfiguration
    : IEntityTypeConfiguration<AgentToolExecution>
{
    public void Configure(EntityTypeBuilder<AgentToolExecution> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("agent_tool_execution");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedOnAdd();

        builder.Property(x => x.ToolName)
            .HasMaxLength(AgentToolExecution.ToolNameMaxLength).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.OccurredAt).IsRequired();
        builder.Property(x => x.DurationMs).IsRequired();
        builder.Property(x => x.ResultTruncated).IsRequired();
        builder.Property(x => x.IsWriteOperation).IsRequired();

        builder.Property(x => x.ParametersJson).HasColumnType("jsonb");
        builder.Property(x => x.ResultPreview).HasMaxLength(AgentToolExecution.PayloadMaxLength);
        builder.Property(x => x.Message).HasMaxLength(AgentToolExecution.PayloadMaxLength);

        builder.HasIndex(x => x.ExecutionId).HasDatabaseName("ix_agent_tool_execution_execution");
        builder.HasIndex(x => x.DemandId).HasDatabaseName("ix_agent_tool_execution_demand");

        // Consulta de segurança: toda recusa de ferramenta, por agente.
        builder.HasIndex(x => new { x.AgentId, x.Status })
            .HasDatabaseName("ix_agent_tool_execution_agent_status");
    }
}

internal sealed class TokenUsageEntityConfiguration : IEntityTypeConfiguration<TokenUsage>
{
    public void Configure(EntityTypeBuilder<TokenUsage> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("token_usage");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedOnAdd();

        builder.Property(x => x.Provider).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.ModelId).HasMaxLength(TokenUsage.ModelIdMaxLength).IsRequired();
        builder.Property(x => x.OccurredAt).IsRequired();

        builder.Property(x => x.InputTokens).IsRequired();
        builder.Property(x => x.OutputTokens).IsRequired();
        builder.Property(x => x.CachedInputTokens).IsRequired();
        builder.Property(x => x.EstimatedCost).HasPrecision(19, 6).IsRequired();
        builder.Property(x => x.ActualCost).HasPrecision(19, 6);
        builder.Property(x => x.Currency).HasMaxLength(3).IsRequired();
        builder.Property(x => x.PricingVersion).HasMaxLength(TokenUsage.PricingVersionMaxLength);
        builder.Property(x => x.DurationMs).IsRequired();

        builder.Ignore(x => x.TotalTokens);

        builder.HasIndex(x => x.ExecutionId).HasDatabaseName("ix_token_usage_execution");

        // Gate de orçamento: o custo acumulado de uma demanda é somado por aqui
        // antes de cada chamada ao modelo (ADR-013).
        builder.HasIndex(x => new { x.DemandId, x.OccurredAt })
            .HasDatabaseName("ix_token_usage_demand");

        // Relatórios de custo por agente e por modelo.
        builder.HasIndex(x => new { x.AgentId, x.OccurredAt })
            .HasDatabaseName("ix_token_usage_agent");
        builder.HasIndex(x => new { x.Provider, x.ModelId, x.OccurredAt })
            .HasDatabaseName("ix_token_usage_model");
    }
}
