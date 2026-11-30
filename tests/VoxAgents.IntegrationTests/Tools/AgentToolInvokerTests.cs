using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VoxAgents.Application.Abstractions;
using VoxAgents.Application.Tools;
using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Auditing;
using VoxAgents.Domain.Executions;
using VoxAgents.IntegrationTests.Api;
using VoxAgents.Infrastructure.Persistence;

namespace VoxAgents.IntegrationTests.Tools;

/// <summary>
/// O portão de autorização e auditoria, com banco real.
///
/// A permissão é verificada contra o banco a cada chamada, e não contra o que o
/// agente afirma: é o que garante que nenhuma instrução dada ao modelo contorne a
/// verificação (especificação, item 18, regra 15).
/// </summary>
public sealed class AgentToolInvokerTests : IDisposable
{
    private readonly string _workspace;

    public AgentToolInvokerTests()
    {
        _workspace = Path.Combine(Path.GetTempPath(), $"voxagents-inv-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_workspace, "src"));
        File.WriteAllText(Path.Combine(_workspace, "src", "w_teste.srw"),
            "$PBExportHeader$w_teste.srw\nglobal type w_teste from window\nend type\n");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_workspace))
            {
                Directory.Delete(_workspace, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Limpeza é conveniência.
        }
    }

    private static VoxAgentsApiFactory CreateFactory() =>
        new(TestDatabase.RequireConnectionString());

    /// <summary>Cria um agente com as permissões pedidas, direto no banco.</summary>
    private static async Task<Guid> SeedAgentAsync(
        IServiceProvider services,
        IReadOnlyCollection<AgentPermissionKind> permissions,
        CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoxAgentsDbContext>();

        var agent = Agent.Create(
            $"agente-{Guid.NewGuid():N}"[..24],
            "Agente de teste",
            "Desenvolvedor",
            AgentSeniority.Senior,
            AgentConfiguration.Create("instruções de teste"),
            AgentModelConfiguration.Create(AiProviderKind.Anthropic, "claude-haiku-5-5"),
            DateTimeOffset.UtcNow);

        foreach (var permission in permissions)
        {
            agent.GrantPermission(permission, DateTimeOffset.UtcNow, "teste");
        }

        db.Agents.Add(agent);
        await db.SaveChangesAsync(ct);

        return agent.Id;
    }

    private ToolCallContext Context(Guid agentId) => new()
    {
        AgentId = agentId,
        DemandId = Guid.CreateVersion7(),
        ExecutionId = Guid.CreateVersion7(),
        WorkspaceRootPath = _workspace,
        WorkspaceAllowsWrite = false
    };

    // --- Catálogo (critério de aceite 7) -----------------------------------

    [Fact]
    public void Registro_NaoTemNenhumaFerramentaDeEscrita()
    {
        // ADR-014: na Sprint 01 a garantia é por ausência de capacidade, não por
        // instrução ao modelo. Este teste falha no momento em que alguém
        // registrar uma ferramenta de escrita.
        using var factory = CreateFactory();
        var registry = factory.Services.GetRequiredService<IToolRegistry>();

        var escrita = registry.Descriptors.Where(d => d.IsWriteOperation).ToArray();

        escrita.ShouldBeEmpty(
            "Nenhuma ferramenta de escrita deve estar registrada na Sprint 01. " +
            $"Encontradas: {string.Join(", ", escrita.Select(d => d.Name))}");

        var permissoesDeEscrita = registry.Descriptors
            .Where(d => AgentPermissions.IsWriteOperation(d.RequiredPermission))
            .ToArray();

        permissoesDeEscrita.ShouldBeEmpty(
            "Nenhuma ferramenta registrada deve exigir permissão de escrita. " +
            $"Encontradas: {string.Join(", ", permissoesDeEscrita.Select(d => d.Name))}");
    }

    [Fact]
    public void Registro_PublicaAsSeisFerramentasDaFaseE()
    {
        using var factory = CreateFactory();
        var registry = factory.Services.GetRequiredService<IToolRegistry>();

        var nomes = registry.Descriptors.Select(d => d.Name).ToArray();

        nomes.ShouldContain("list_directory");
        nomes.ShouldContain("find_files");
        nomes.ShouldContain("read_file");
        nomes.ShouldContain("search_content");
        nomes.ShouldContain("list_powerbuilder_objects");
        nomes.ShouldContain("analyze_powerbuilder_object");
    }

    [Fact]
    public void DescriptorsFor_OferecemApenasOQueOAgentePodeUsar()
    {
        // Oferecer ao modelo uma ferramenta que ele não pode usar gera tentativa,
        // recusa e custo, sem nenhum ganho.
        using var factory = CreateFactory();
        var registry = factory.Services.GetRequiredService<IToolRegistry>();

        var apenasLeitura = registry.DescriptorsFor([AgentPermissionKind.FileSystemRead]);

        apenasLeitura.Select(d => d.Name).ShouldBe(["read_file"]);

        registry.DescriptorsFor([]).ShouldBeEmpty();
    }

    // --- Permissão (critério de aceite 5) ----------------------------------

    [Fact]
    public async Task Invoke_SemAPermissaoExigida_ERecusadoEAuditado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();

        // Agente com permissão de listar, mas não de ler.
        var agentId = await SeedAgentAsync(
            factory.Services, [AgentPermissionKind.FileSystemList], ct);

        var context = Context(agentId);

        using var scope = factory.Services.CreateScope();
        var invoker = scope.ServiceProvider.GetRequiredService<IAgentToolInvoker>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var result = await invoker.InvokeAsync(
            "read_file", """{"path":"src\\w_teste.srw"}""", context, ct);

        result.Status.ShouldBe(ToolExecutionStatus.Denied);
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("FileSystemRead");
        result.Message.ShouldContain("não existe ferramenta que conceda permissão");

        await unitOfWork.SaveChangesAsync(ct);

        using var verify = factory.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<VoxAgentsDbContext>();

        // A tentativa recusada fica registrada nas duas trilhas: a de ferramentas
        // e a de auditoria transversal, com categoria de segurança.
        var toolExecution = await db.AgentToolExecutions
            .AsNoTracking()
            .SingleAsync(e => e.ExecutionId == context.ExecutionId, ct);

        toolExecution.Status.ShouldBe(ToolExecutionStatus.Denied);
        toolExecution.ToolName.ShouldBe("read_file");
        toolExecution.IsWriteOperation.ShouldBeFalse();

        var audit = await db.AuditLogs
            .AsNoTracking()
            .Where(a => a.CorrelationId == context.ExecutionId.ToString("N"))
            .ToListAsync(ct);

        audit.ShouldContain(a =>
            a.Action == "ToolExecutionDenied"
            && a.Outcome == AuditOutcome.Denied
            && a.Category == AuditCategory.Security);
    }

    [Fact]
    public async Task Invoke_ComAPermissao_ExecutaEAuditaComDuracao()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();

        var agentId = await SeedAgentAsync(
            factory.Services, [AgentPermissionKind.FileSystemRead], ct);

        var context = Context(agentId);

        using var scope = factory.Services.CreateScope();
        var invoker = scope.ServiceProvider.GetRequiredService<IAgentToolInvoker>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var result = await invoker.InvokeAsync(
            "read_file", """{"path":"src\\w_teste.srw"}""", context, ct);

        result.Status.ShouldBe(ToolExecutionStatus.Succeeded);
        result.ResultJson.ShouldNotBeNull();
        result.ResultJson.ShouldContain("w_teste");

        await unitOfWork.SaveChangesAsync(ct);

        using var verify = factory.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<VoxAgentsDbContext>();

        var toolExecution = await db.AgentToolExecutions
            .AsNoTracking()
            .SingleAsync(e => e.ExecutionId == context.ExecutionId, ct);

        toolExecution.Status.ShouldBe(ToolExecutionStatus.Succeeded);
        toolExecution.DurationMs.ShouldBeGreaterThanOrEqualTo(0);
        toolExecution.ParametersJson.ShouldNotBeNull();

        // read_file declara ParametersOnly: o conteúdo do arquivo é código do
        // cliente e não vai para a auditoria.
        toolExecution.ResultPreview.ShouldBeNull();
    }

    [Fact]
    public async Task Invoke_FerramentaComAuditoriaDeResultado_GuardaORecorte()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();

        var agentId = await SeedAgentAsync(
            factory.Services, [AgentPermissionKind.FileSystemList], ct);

        var context = Context(agentId);

        using var scope = factory.Services.CreateScope();
        var invoker = scope.ServiceProvider.GetRequiredService<IAgentToolInvoker>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var result = await invoker.InvokeAsync("list_directory", "{}", context, ct);

        result.Status.ShouldBe(ToolExecutionStatus.Succeeded);

        await unitOfWork.SaveChangesAsync(ct);

        using var verify = factory.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<VoxAgentsDbContext>();

        var toolExecution = await db.AgentToolExecutions
            .AsNoTracking()
            .SingleAsync(e => e.ExecutionId == context.ExecutionId, ct);

        // list_directory declara ParametersAndResultPreview: o resultado é
        // estrutura de diretórios, não conteúdo de código.
        toolExecution.ResultPreview.ShouldNotBeNull();
    }

    [Fact]
    public async Task Invoke_FerramentaInexistente_ENotFoundEListaAsDisponiveis()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();

        var agentId = await SeedAgentAsync(
            factory.Services, [AgentPermissionKind.FileSystemRead], ct);

        var context = Context(agentId);

        using var scope = factory.Services.CreateScope();
        var invoker = scope.ServiceProvider.GetRequiredService<IAgentToolInvoker>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var result = await invoker.InvokeAsync("delete_everything", "{}", context, ct);

        result.Status.ShouldBe(ToolExecutionStatus.NotFound);
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("read_file", Case.Insensitive);

        await unitOfWork.SaveChangesAsync(ct);

        using var verify = factory.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<VoxAgentsDbContext>();

        // Chamada a ferramenta inexistente também é auditada: é sinal de que o
        // modelo está tentando algo que não existe, e isso é informação.
        var toolExecution = await db.AgentToolExecutions
            .AsNoTracking()
            .SingleAsync(e => e.ExecutionId == context.ExecutionId, ct);

        toolExecution.ToolName.ShouldBe("delete_everything");
        toolExecution.Status.ShouldBe(ToolExecutionStatus.NotFound);
    }

    [Fact]
    public async Task Invoke_AgenteInexistente_ERecusado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();

        var context = Context(Guid.CreateVersion7());

        using var scope = factory.Services.CreateScope();
        var invoker = scope.ServiceProvider.GetRequiredService<IAgentToolInvoker>();

        var result = await invoker.InvokeAsync("list_directory", "{}", context, ct);

        // Sem permissões conhecidas, nada executa.
        result.Status.ShouldBe(ToolExecutionStatus.Denied);
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("não foi encontrado");
    }

    [Fact]
    public async Task Invoke_TentativaDeEscaparDoWorkspace_ERecusadaEAuditadaComoSeguranca()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();

        var agentId = await SeedAgentAsync(
            factory.Services, [AgentPermissionKind.FileSystemRead], ct);

        var context = Context(agentId);

        using var scope = factory.Services.CreateScope();
        var invoker = scope.ServiceProvider.GetRequiredService<IAgentToolInvoker>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var result = await invoker.InvokeAsync(
            "read_file", """{"path":"..\\..\\windows\\system32\\drivers\\etc\\hosts"}""",
            context, ct);

        result.Status.ShouldBe(ToolExecutionStatus.Denied);

        await unitOfWork.SaveChangesAsync(ct);

        using var verify = factory.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<VoxAgentsDbContext>();

        var audit = await db.AuditLogs
            .AsNoTracking()
            .Where(a => a.CorrelationId == context.ExecutionId.ToString("N"))
            .ToListAsync(ct);

        audit.ShouldContain(a =>
            a.Category == AuditCategory.Security && a.Outcome == AuditOutcome.Denied);
    }
}
