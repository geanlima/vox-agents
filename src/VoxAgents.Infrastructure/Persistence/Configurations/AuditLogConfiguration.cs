using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VoxAgents.Domain.Auditing;

namespace VoxAgents.Infrastructure.Persistence.Configurations;

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("audit_log");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedOnAdd();

        builder.Property(x => x.OccurredAt).IsRequired();

        // Enums persistidos como texto: legiveis em consulta direta ao banco e
        // estaveis diante de reordenacao dos membros do enum.
        builder.Property(x => x.Category).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.ActorType).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(32).IsRequired();

        builder.Property(x => x.Action).HasMaxLength(AuditLog.ActionMaxLength).IsRequired();
        builder.Property(x => x.ActorId).HasMaxLength(AuditLog.IdentifierMaxLength);
        builder.Property(x => x.SubjectType).HasMaxLength(AuditLog.IdentifierMaxLength);
        builder.Property(x => x.SubjectId).HasMaxLength(AuditLog.IdentifierMaxLength);
        builder.Property(x => x.Detail).HasMaxLength(AuditLog.DetailMaxLength);
        builder.Property(x => x.CorrelationId).HasMaxLength(AuditLog.CorrelationIdMaxLength);
        builder.Property(x => x.DetailTruncated).IsRequired();

        // Consultas previstas: timeline geral, auditoria de um sujeito e
        // rastreio de uma execucao inteira por correlacao.
        builder.HasIndex(x => x.OccurredAt).HasDatabaseName("ix_audit_log_occurred_at");
        builder.HasIndex(x => new { x.SubjectType, x.SubjectId })
            .HasDatabaseName("ix_audit_log_subject");
        builder.HasIndex(x => x.CorrelationId).HasDatabaseName("ix_audit_log_correlation_id");
        builder.HasIndex(x => new { x.Category, x.Outcome })
            .HasDatabaseName("ix_audit_log_category_outcome");
    }
}
