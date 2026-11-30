using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VoxAgents.Domain.Projects;

namespace VoxAgents.Infrastructure.Persistence.Configurations;

internal sealed class ProjectEntityConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("project");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Name).HasMaxLength(Project.NameMaxLength).IsRequired();
        builder.Property(x => x.Code).HasMaxLength(Project.CodeMaxLength).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(Project.DescriptionMaxLength);
        builder.Property(x => x.RepositoryUrl).HasMaxLength(Project.RepositoryUrlMaxLength);
        builder.Property(x => x.DefaultBranch).HasMaxLength(Project.BranchMaxLength);

        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.VersionControl).HasConversion<string>().HasMaxLength(16).IsRequired();

        builder.Property(x => x.IsActive).IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();

        builder.Property(x => x.AllowExternalAiProviders).IsRequired();
        builder.Property(x => x.ExternalAiAuthorizedBy).HasMaxLength(200);

        builder.Property(x => x.MaxTokensPerDemand);
        builder.Property(x => x.MaxCostPerDemand).HasPrecision(19, 6);

        builder.HasMany(x => x.Workspaces)
            .WithOne()
            .HasForeignKey(x => x.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.Workspaces).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.Code).IsUnique().HasDatabaseName("ux_project_code");
        builder.HasIndex(x => x.IsActive).HasDatabaseName("ix_project_is_active");
    }
}

internal sealed class ProjectWorkspaceEntityConfiguration : IEntityTypeConfiguration<ProjectWorkspace>
{
    public void Configure(EntityTypeBuilder<ProjectWorkspace> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("project_workspace");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Name).HasMaxLength(ProjectWorkspace.NameMaxLength).IsRequired();
        builder.Property(x => x.RootPath)
            .HasMaxLength(ProjectWorkspace.RootPathMaxLength).IsRequired();

        builder.Property(x => x.Purpose).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.IsActive).IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.Branch).HasMaxLength(200);
        builder.Property(x => x.SourceCommit).HasMaxLength(64);

        // Derivada da finalidade. Persistir abriria a porta para um workspace
        // marcado como somente leitura com a coluna dizendo que aceita escrita.
        builder.Ignore(x => x.AllowsWrite);

        // Um diretório não pode ser raiz de dois workspaces do mesmo projeto:
        // dois path jails sobre a mesma árvore não isolam nada.
        builder.HasIndex(x => new { x.ProjectId, x.RootPath }).IsUnique()
            .HasDatabaseName("ux_project_workspace_project_root");

        builder.HasIndex(x => x.DemandId).HasDatabaseName("ix_project_workspace_demand");
    }
}
