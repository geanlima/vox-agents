using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VoxAgents.Domain.Demands;

namespace VoxAgents.Infrastructure.Persistence.Configurations;

internal sealed class DemandEntityConfiguration : IEntityTypeConfiguration<Demand>
{
    public void Configure(EntityTypeBuilder<Demand> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("demand");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.ExternalId).HasMaxLength(Demand.ExternalIdMaxLength);
        builder.Property(x => x.Title).HasMaxLength(Demand.TitleMaxLength).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(Demand.DescriptionMaxLength).IsRequired();
        builder.Property(x => x.AcceptanceCriteria).HasMaxLength(Demand.AcceptanceCriteriaMaxLength);
        builder.Property(x => x.Branch).HasMaxLength(Demand.BranchMaxLength);
        builder.Property(x => x.WorkspacePath).HasMaxLength(400);
        builder.Property(x => x.ApprovedBy).HasMaxLength(200);

        // Enums como texto: a situação de uma demanda é lida direto no psql em
        // qualquer diagnóstico, e um inteiro ali não diz nada.
        builder.Property(x => x.Type).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Priority).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.Complexity).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.PreviousStatus).HasConversion<string>().HasMaxLength(32);

        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.IsApproved).IsRequired();
        builder.Property(x => x.ReworkCycles).IsRequired();
        builder.Property(x => x.MaxAutomaticReworkCycles).IsRequired();

        builder.Ignore(x => x.HasAnalysis);

        builder.HasMany(x => x.StatusHistory)
            .WithOne()
            .HasForeignKey(x => x.DemandId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(x => x.Analyses)
            .WithOne()
            .HasForeignKey(x => x.DemandId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.StatusHistory).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(x => x.Analyses).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.ProjectId).HasDatabaseName("ix_demand_project");

        // Índice da fila de trabalho do Worker (ADR-010): o consumo é
        // WHERE status = 'Assigned' ORDER BY priority DESC, created_at
        // com FOR UPDATE SKIP LOCKED.
        builder.HasIndex(x => new { x.Status, x.Priority, x.CreatedAt })
            .HasDatabaseName("ix_demand_queue");

        builder.HasIndex(x => x.DeveloperAgentId).HasDatabaseName("ix_demand_developer_agent");

        // Identificador externo é único quando informado. O filtro parcial permite
        // várias demandas sem identificador externo.
        builder.HasIndex(x => x.ExternalId)
            .IsUnique()
            .HasFilter("external_id IS NOT NULL")
            .HasDatabaseName("ux_demand_external_id");
    }
}

internal sealed class DemandStatusHistoryEntityConfiguration
    : IEntityTypeConfiguration<DemandStatusHistory>
{
    public void Configure(EntityTypeBuilder<DemandStatusHistory> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("demand_status_history");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedOnAdd();

        builder.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Actor).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.ActorId).HasMaxLength(DemandStatusHistory.ActorIdMaxLength);
        builder.Property(x => x.Reason).HasMaxLength(DemandStatusHistory.ReasonMaxLength);
        builder.Property(x => x.OccurredAt).IsRequired();

        builder.HasIndex(x => new { x.DemandId, x.OccurredAt })
            .HasDatabaseName("ix_demand_status_history_demand");
        builder.HasIndex(x => x.ExecutionId).HasDatabaseName("ix_demand_status_history_execution");
    }
}

internal sealed class DemandAnalysisEntityConfiguration : IEntityTypeConfiguration<DemandAnalysis>
{
    public void Configure(EntityTypeBuilder<DemandAnalysis> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("demand_analysis");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Summary).HasMaxLength(DemandAnalysis.SummaryMaxLength).IsRequired();
        builder.Property(x => x.InvestigationSummary)
            .HasMaxLength(DemandAnalysis.InvestigationSummaryMaxLength).IsRequired();

        // Listas estruturadas em jsonb: são consultáveis no PostgreSQL e evitam
        // oito tabelas filhas que só a análise lê.
        foreach (var jsonProperty in new[]
                 {
                     nameof(DemandAnalysis.AffectedObjectsJson),
                     nameof(DemandAnalysis.DependenciesJson),
                     nameof(DemandAnalysis.ImplementationStepsJson),
                     nameof(DemandAnalysis.RisksJson),
                     nameof(DemandAnalysis.AssumptionsJson),
                     nameof(DemandAnalysis.BlockersJson),
                     nameof(DemandAnalysis.OpenQuestionsJson),
                     nameof(DemandAnalysis.SuspiciousContentJson)
                 })
        {
            builder.Property(jsonProperty).HasColumnType("jsonb").IsRequired();
        }

        builder.Property(x => x.RequiresApproval).IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();

        builder.HasOne(x => x.Estimate)
            .WithOne()
            .HasForeignKey<DemandEstimate>(x => x.AnalysisId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.DemandId, x.CreatedAt })
            .HasDatabaseName("ix_demand_analysis_demand");
        builder.HasIndex(x => x.AgentId).HasDatabaseName("ix_demand_analysis_agent");
        builder.HasIndex(x => x.ExecutionId).HasDatabaseName("ix_demand_analysis_execution");
    }
}

internal sealed class DemandEstimateEntityConfiguration : IEntityTypeConfiguration<DemandEstimate>
{
    public void Configure(EntityTypeBuilder<DemandEstimate> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("demand_estimate");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Complexity).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.ConfidenceLevel).HasConversion<string>().HasMaxLength(16).IsRequired();

        builder.Property(x => x.HumanEffortMinutesMin).IsRequired();
        builder.Property(x => x.HumanEffortMinutesMax).IsRequired();
        builder.Property(x => x.EstimatedAgentMinutesMin).IsRequired();
        builder.Property(x => x.EstimatedAgentMinutesMax).IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();

        builder.Ignore(x => x.AgentTimeWithinEstimate);

        // Constraints no banco, não só no domínio: a calibração de estimativas da
        // Sprint 04 vai ler esta tabela por SQL, e um intervalo invertido gravado
        // por um caminho futuro envenenaria o histórico em silêncio.
        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "ck_demand_estimate_human_range",
                "human_effort_minutes_min > 0 AND human_effort_minutes_max >= human_effort_minutes_min");

            t.HasCheckConstraint(
                "ck_demand_estimate_agent_range",
                "estimated_agent_minutes_min > 0 AND estimated_agent_minutes_max >= estimated_agent_minutes_min");
        });

        builder.HasIndex(x => x.DemandId).HasDatabaseName("ix_demand_estimate_demand");
        builder.HasIndex(x => x.AnalysisId).IsUnique().HasDatabaseName("ux_demand_estimate_analysis");
    }
}
