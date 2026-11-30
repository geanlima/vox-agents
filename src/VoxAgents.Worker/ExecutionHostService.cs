using VoxAgents.Application.Abstractions;

namespace VoxAgents.Worker;

/// <summary>
/// Host de execução dos agentes.
///
/// Consome a fila de demandas (ADR-010) e aciona o motor. Mantém no máximo
/// <see cref="MaxConcurrentExecutions"/> execuções em paralelo: a máquina tem
/// 15,7 GB de RAM, e dobrar a concorrência não dobra a vazão quando cada execução
/// passa a maior parte do tempo esperando o provedor.
///
/// Na parada, as execuções em andamento são canceladas, não abandonadas: o estado
/// vive no banco e o checkpoint permite retomá-las na próxima subida.
///
/// O log usa delegados gerados por <c>[LoggerMessage]</c>: este processo roda por
/// horas e registra cada passo de cada agente.
/// </summary>
internal sealed partial class ExecutionHostService(
    IServiceProvider serviceProvider,
    ILogger<ExecutionHostService> logger) : BackgroundService
{
    /// <summary>Execuções simultâneas. Conservador por causa da RAM disponível.</summary>
    public const int MaxConcurrentExecutions = 2;

    /// <summary>Pausa quando a fila está vazia. Curta o bastante para parecer imediato.</summary>
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Idade do heartbeat a partir da qual uma execução em <c>Running</c> é
    /// considerada órfã. Mais que o timeout de uma ferramenta, para não recuperar
    /// execução que está apenas lenta.
    /// </summary>
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);

    private readonly string _workerId =
        $"{Environment.MachineName}/{Environment.ProcessId}";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogHostStarted(logger, _workerId, MaxConcurrentExecutions);

        await VerifyDatabaseAsync(stoppingToken).ConfigureAwait(false);
        await RecoverOrphanedExecutionsAsync(stoppingToken).ConfigureAwait(false);

        using var slots = new SemaphoreSlim(MaxConcurrentExecutions, MaxConcurrentExecutions);
        var running = new List<Task>();

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await slots.WaitAsync(stoppingToken).ConfigureAwait(false);

                Guid? demandId;

                try
                {
                    demandId = await ClaimNextAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Falha ao consultar a fila não derruba o host: a próxima volta
                    // tenta de novo. Derrubar faria um erro transitório de banco
                    // parar toda a operação.
                    LogQueueFailure(logger, ex);
                    slots.Release();
                    await Task.Delay(IdleDelay, stoppingToken).ConfigureAwait(false);
                    continue;
                }

                if (demandId is not { } claimed)
                {
                    slots.Release();
                    await Task.Delay(IdleDelay, stoppingToken).ConfigureAwait(false);
                    continue;
                }

                running.Add(RunAndReleaseAsync(claimed, slots, stoppingToken));
                running.RemoveAll(t => t.IsCompleted);
            }
        }
        catch (OperationCanceledException)
        {
            // O valor é calculado antes da chamada, e não como argumento dela:
            // argumento com invocação é avaliado mesmo com o log desligado.
            var pending = 0;

            foreach (var task in running)
            {
                if (!task.IsCompleted)
                {
                    pending++;
                }
            }

            LogHostStopping(logger, pending);
        }

        // Espera as execuções em andamento reagirem ao cancelamento. O estado
        // delas já está no banco; o que falta é fecharem o registro.
        await Task.WhenAll(running).ConfigureAwait(false);

        LogHostStopped(logger);
    }

    private async Task<Guid?> ClaimNextAsync(CancellationToken cancellationToken)
    {
        using var scope = serviceProvider.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<IDemandQueue>();

        return await queue.TryClaimNextAsync(_workerId, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunAndReleaseAsync(
        Guid demandId, SemaphoreSlim slots, CancellationToken stoppingToken)
    {
        try
        {
            using var scope = serviceProvider.CreateScope();

            var executions = scope.ServiceProvider.GetRequiredService<IAgentExecutionRepository>();
            var demands = scope.ServiceProvider.GetRequiredService<IDemandRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var engine = scope.ServiceProvider.GetRequiredService<IAgentExecutionEngine>();
            var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();

            var demand = await demands.FindByIdForTransitionAsync(demandId, stoppingToken)
                .ConfigureAwait(false);

            if (demand?.DeveloperAgentId is not { } agentId)
            {
                LogDemandWithoutAgent(logger, demandId);
                return;
            }

            var execution = Domain.Executions.AgentExecution.Create(
                demand.Id, agentId,
                $"Analisar a demanda '{demand.Title}' e produzir estimativa fundamentada.",
                time.GetUtcNow());

            executions.Add(execution);
            await unitOfWork.SaveChangesAsync(stoppingToken).ConfigureAwait(false);

            var outcome = await engine.RunAsync(execution.Id, stoppingToken).ConfigureAwait(false);

            LogExecutionFinished(
                logger, demandId, outcome.Status, outcome.DemandStatus,
                outcome.Iterations, outcome.ToolCalls, outcome.TotalCost);
        }
        catch (OperationCanceledException)
        {
            // Parada do host. O checkpoint no banco permite retomar.
            LogExecutionInterrupted(logger, demandId);
        }
        catch (Exception ex)
        {
            // Uma execução que explode não derruba o host nem as outras.
            LogExecutionFailure(logger, demandId, ex);
        }
        finally
        {
            slots.Release();
        }
    }

    /// <summary>
    /// Marca como retomáveis as execuções que ficaram em <c>Running</c> sem
    /// heartbeat — tipicamente porque o processo anterior foi morto.
    ///
    /// Esta versão apenas <b>registra</b> o que encontrou. Retomar
    /// automaticamente na subida exigiria saber que a execução não está rodando
    /// em outra instância, e essa coordenação é da Sprint 04. Registrar em vez de
    /// agir é a escolha certa aqui: duas instâncias retomando a mesma execução
    /// gastariam o dobro e produziriam dois resultados.
    /// </summary>
    private async Task RecoverOrphanedExecutionsAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = serviceProvider.CreateScope();

            var executions = scope.ServiceProvider.GetRequiredService<IAgentExecutionRepository>();
            var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();

            var orphans = await executions
                .ListResumableAsync(time.GetUtcNow() - StaleAfter, cancellationToken)
                .ConfigureAwait(false);

            if (orphans.Count > 0)
            {
                LogOrphansFound(
                    logger, orphans.Count,
                    string.Join(", ", orphans.Take(5).Select(o => o.Id.ToString("N")[..8])));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOrphanScanFailed(logger, ex);
        }
    }

    private async Task VerifyDatabaseAsync(CancellationToken cancellationToken)
    {
        using var scope = serviceProvider.CreateScope();
        var connectivity = scope.ServiceProvider.GetRequiredService<IVoxAgentsDbConnectivity>();

        try
        {
            var version = await connectivity.GetServerVersionAsync(cancellationToken).ConfigureAwait(false);
            var status = await connectivity.GetMigrationStatusAsync(cancellationToken).ConfigureAwait(false);

            LogDatabaseConnected(logger, version, status.AppliedCount, status.PendingMigrations.Count);

            if (!status.IsUpToDate)
            {
                LogPendingMigrations(logger, status.PendingMigrations.Count);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Falha de banco na inicialização não derruba o host: o processo segue
            // vivo e o health check reporta indisponibilidade.
            LogDatabaseVerificationFailed(logger, ex);
        }
    }

    [LoggerMessage(EventId = 1000, Level = LogLevel.Information,
        Message = "Host de execução iniciado. Worker: {WorkerId}. Concorrência: {MaxConcurrency}.")]
    private static partial void LogHostStarted(ILogger logger, string workerId, int maxConcurrency);

    [LoggerMessage(EventId = 1001, Level = LogLevel.Information,
        Message = "Host de execução encerrando. {Running} execução(ões) em andamento serão canceladas.")]
    private static partial void LogHostStopping(ILogger logger, int running);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Information,
        Message = "Host de execução encerrado.")]
    private static partial void LogHostStopped(ILogger logger);

    [LoggerMessage(EventId = 1003, Level = LogLevel.Information,
        Message = "Banco conectado. PostgreSQL {ServerVersion}. Migrations aplicadas: {Applied}. Pendentes: {Pending}.")]
    private static partial void LogDatabaseConnected(
        ILogger logger, string? serverVersion, int applied, int pending);

    [LoggerMessage(EventId = 1004, Level = LogLevel.Warning,
        Message = "Existem {Count} migrations pendentes. O Worker não aplica migrations automaticamente (ADR-010).")]
    private static partial void LogPendingMigrations(ILogger logger, int count);

    [LoggerMessage(EventId = 1005, Level = LogLevel.Error,
        Message = "Não foi possível verificar o banco de dados na inicialização.")]
    private static partial void LogDatabaseVerificationFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 1006, Level = LogLevel.Error,
        Message = "Falha ao consultar a fila de demandas. O host continua e tenta na próxima volta.")]
    private static partial void LogQueueFailure(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 1007, Level = LogLevel.Information,
        Message = "Execução da demanda {DemandId} terminou como {ExecutionStatus}. " +
                  "Demanda: {DemandStatus}. Iterações: {Iterations}. Ferramentas: {ToolCalls}. Custo: {Cost}.")]
    private static partial void LogExecutionFinished(
        ILogger logger, Guid demandId,
        Domain.Executions.ExecutionStatus executionStatus,
        Domain.Demands.DemandStatus? demandStatus,
        int iterations, int toolCalls, decimal cost);

    [LoggerMessage(EventId = 1008, Level = LogLevel.Warning,
        Message = "Execução da demanda {DemandId} interrompida pela parada do host. " +
                  "O checkpoint permite retomá-la.")]
    private static partial void LogExecutionInterrupted(ILogger logger, Guid demandId);

    [LoggerMessage(EventId = 1009, Level = LogLevel.Error,
        Message = "Execução da demanda {DemandId} falhou de forma não tratada.")]
    private static partial void LogExecutionFailure(ILogger logger, Guid demandId, Exception exception);

    [LoggerMessage(EventId = 1010, Level = LogLevel.Warning,
        Message = "Demanda {DemandId} adquirida da fila sem agente desenvolvedor atribuído. Ignorada.")]
    private static partial void LogDemandWithoutAgent(ILogger logger, Guid demandId);

    [LoggerMessage(EventId = 1011, Level = LogLevel.Warning,
        Message = "{Count} execução(ões) em Running sem heartbeat recente, candidatas a retomada: {Ids}. " +
                  "A retomada automática exige coordenação entre instâncias (Sprint 04) e não é feita aqui.")]
    private static partial void LogOrphansFound(ILogger logger, int count, string ids);

    [LoggerMessage(EventId = 1012, Level = LogLevel.Error,
        Message = "Falha ao procurar execuções órfãs na inicialização.")]
    private static partial void LogOrphanScanFailed(ILogger logger, Exception exception);
}
