using Microsoft.EntityFrameworkCore;
using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Auditing;
using VoxAgents.Domain.Costs;
using VoxAgents.Domain.Demands;
using VoxAgents.Domain.Executions;
using VoxAgents.Domain.Projects;

namespace VoxAgents.Infrastructure.Persistence;

/// <summary>
/// Contexto unico da plataforma. Monolito modular (ADR-002): um banco, um contexto,
/// com fronteiras de modulo garantidas por configuracao e por camada, nao por schema.
/// </summary>
public sealed class VoxAgentsDbContext(DbContextOptions<VoxAgentsDbContext> options)
    : DbContext(options)
{
    /// <summary>Trilha de auditoria. Append-only: ver <see cref="SaveChangesAsync"/>.</summary>
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    /// <summary>Profissionais virtuais. Agentes são configuração, não código (ADR-018).</summary>
    public DbSet<Agent> Agents => Set<Agent>();

    public DbSet<Project> Projects => Set<Project>();

    /// <summary>Diretórios autorizados. Raiz do path jail.</summary>
    public DbSet<ProjectWorkspace> ProjectWorkspaces => Set<ProjectWorkspace>();

    public DbSet<Demand> Demands => Set<Demand>();

    /// <summary>Histórico de transições. Consultado sem carregar a demanda inteira.</summary>
    public DbSet<DemandStatusHistory> DemandStatusHistory => Set<DemandStatusHistory>();

    public DbSet<DemandAnalysis> DemandAnalyses => Set<DemandAnalysis>();

    public DbSet<DemandEstimate> DemandEstimates => Set<DemandEstimate>();

    public DbSet<AgentExecution> AgentExecutions => Set<AgentExecution>();

    public DbSet<AgentExecutionStep> AgentExecutionSteps => Set<AgentExecutionStep>();

    /// <summary>
    /// Auditoria de ferramentas, incluindo as recusadas. Exposta como conjunto
    /// próprio porque é consultada por agente e por desfecho, sem passar pela
    /// execução.
    /// </summary>
    public DbSet<AgentToolExecution> AgentToolExecutions => Set<AgentToolExecution>();

    public DbSet<TokenUsage> TokenUsages => Set<TokenUsage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(VoxAgentsDbContext).Assembly);

        base.OnModelCreating(modelBuilder);
    }

    /// <summary>
    /// Impede, em tempo de execucao, alteracao ou remocao de registros de auditoria.
    /// A garantia nao e apenas de convencao: qualquer tentativa falha aqui.
    /// </summary>
    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        GuardAuditImmutability();
        return base.SaveChangesAsync(cancellationToken);
    }

    public override int SaveChanges()
    {
        GuardAuditImmutability();
        return base.SaveChanges();
    }

    private void GuardAuditImmutability()
    {
        foreach (var entry in ChangeTracker.Entries<AuditLog>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "A trilha de auditoria e append-only: alteracao e remocao de AuditLog nao sao permitidas.");
            }
        }
    }
}
