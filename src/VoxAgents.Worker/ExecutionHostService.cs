using VoxAgents.Application.Abstractions;

namespace VoxAgents.Worker;

/// <summary>
/// Host de execucao dos agentes.
///
/// Fase B: apenas valida a conectividade com o banco na inicializacao e mantem o
/// processo vivo. A Fase F substitui o corpo pelo consumo da fila de demandas com
/// SELECT ... FOR UPDATE SKIP LOCKED (ADR-010), com checkpoint e retomada.
///
/// O log usa delegados gerados por [LoggerMessage]: este processo roda por horas e
/// registra cada passo de cada agente, entao o custo de log importa.
/// </summary>
internal sealed partial class ExecutionHostService(
    IServiceProvider serviceProvider,
    ILogger<ExecutionHostService> logger) : BackgroundService
{
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogHostStarted(logger);

        await VerifyDatabaseAsync(stoppingToken).ConfigureAwait(false);

        using var timer = new PeriodicTimer(HeartbeatInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                // Fase F: aqui entra a aquisicao de demandas pendentes.
                LogHeartbeat(logger);
            }
        }
        catch (OperationCanceledException)
        {
            LogHostStopped(logger);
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
            // Falha de banco na inicializacao nao derruba o host: o processo segue vivo
            // e o health check reporta indisponibilidade.
            LogDatabaseVerificationFailed(logger, ex);
        }
    }

    [LoggerMessage(EventId = 1000, Level = LogLevel.Information,
        Message = "Host de execucao do VoxAgents iniciado.")]
    private static partial void LogHostStarted(ILogger logger);

    [LoggerMessage(EventId = 1001, Level = LogLevel.Information,
        Message = "Host de execucao do VoxAgents encerrado a pedido.")]
    private static partial void LogHostStopped(ILogger logger);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Debug,
        Message = "Host de execucao ativo. Nenhuma demanda em processamento (Fase B).")]
    private static partial void LogHeartbeat(ILogger logger);

    [LoggerMessage(EventId = 1003, Level = LogLevel.Information,
        Message = "Banco conectado. PostgreSQL {ServerVersion}. Migrations aplicadas: {Applied}. Pendentes: {Pending}.")]
    private static partial void LogDatabaseConnected(
        ILogger logger, string? serverVersion, int applied, int pending);

    [LoggerMessage(EventId = 1004, Level = LogLevel.Warning,
        Message = "Existem {Count} migrations pendentes. O Worker nao aplica migrations automaticamente (ADR-010).")]
    private static partial void LogPendingMigrations(ILogger logger, int count);

    [LoggerMessage(EventId = 1005, Level = LogLevel.Error,
        Message = "Nao foi possivel verificar o banco de dados na inicializacao.")]
    private static partial void LogDatabaseVerificationFailed(ILogger logger, Exception exception);
}
