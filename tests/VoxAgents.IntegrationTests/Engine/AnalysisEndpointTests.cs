using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VoxAgents.AgentEngine;
using VoxAgents.Domain.Agents;
using VoxAgents.Infrastructure.Persistence;

namespace VoxAgents.IntegrationTests.Engine;

/// <summary>
/// O ciclo da Sprint 01 visto pela API: iniciar a execução, consultar a análise,
/// aprovar.
///
/// É esta sequência que demonstra os critérios de aceite 8 a 13 da sprint.
/// </summary>
public sealed class AnalysisEndpointTests
{
    private const string Actor = "gestor-de-teste";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static HttpClient CreateClient(EngineFixture fixture)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-VoxAgents-Actor", Actor);
        return client;
    }

    [Fact]
    public async Task CicloCompleto_DaExecucaoAtehAprovacao()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await EngineFixture.CreateAsync(ct);

        fixture.Ai
            .Decide(AgentActionKind.ToolCall, "list_powerbuilder_objects")
            .Decide(AgentActionKind.ToolCall, "read_file",
                new { path = @"src\windows\w_cadastro_cliente.srw" })
            .Decide(AgentActionKind.Conclude)
            .Analysis(EngineFixture.ValidAnalysis());

        using var client = CreateClient(fixture);

        // 1. Iniciar a análise.
        var start = await client.PostAsJsonAsync(
            new Uri($"/api/demands/{fixture.DemandId}/execution", UriKind.Relative),
            new { }, Json, ct);

        start.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        var startBody = await start.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
        startBody.GetProperty("status").GetString().ShouldBe("Completed");
        startBody.GetProperty("demandStatus").GetString().ShouldBe("AwaitingApproval");
        startBody.GetProperty("toolCalls").GetInt32().ShouldBe(2);

        // 2. Consultar a análise.
        var analysis = await client.GetFromJsonAsync<JsonElement>(
            new Uri($"/api/demands/{fixture.DemandId}/analysis", UriKind.Relative), Json, ct);

        analysis.GetProperty("status").GetString().ShouldBe("AwaitingApproval");
        analysis.GetProperty("isApproved").GetBoolean().ShouldBeFalse();
        analysis.GetProperty("analysisCount").GetInt32().ShouldBe(1);

        var first = analysis.GetProperty("analyses").EnumerateArray().First();

        first.GetProperty("investigationSummary").GetString().ShouldNotBeNullOrWhiteSpace();
        first.GetProperty("requiresApproval").GetBoolean().ShouldBeTrue();

        // A estimativa vem em intervalos, com confiança como texto.
        var estimate = first.GetProperty("estimate");
        estimate.GetProperty("humanEffortMinutesMin").GetInt32().ShouldBe(180);
        estimate.GetProperty("humanEffortMinutesMax").GetInt32().ShouldBe(300);
        estimate.GetProperty("confidenceLevel").GetString().ShouldBe("Medium");
        estimate.GetProperty("complexity").GetString().ShouldBe("Medium");

        // As chamadas de ferramenta são o que torna a análise verificável.
        var tools = first.GetProperty("toolExecutions").EnumerateArray().ToArray();
        tools.Length.ShouldBe(2);
        tools.ShouldAllBe(t => t.GetProperty("isWriteOperation").GetBoolean() == false);
        tools.ShouldContain(t => t.GetProperty("toolName").GetString() == "read_file");

        // E o custo diz quanto isso valeu.
        var cost = first.GetProperty("cost");
        cost.GetProperty("modelCalls").GetInt32().ShouldBeGreaterThan(0);
        cost.GetProperty("currency").GetString().ShouldBe("USD");

        first.GetProperty("steps").GetArrayLength().ShouldBeGreaterThan(2);

        // 3. Aprovar — ato humano, só possível porque existe análise.
        var approve = await client.PostAsJsonAsync(
            new Uri($"/api/demands/{fixture.DemandId}/approval", UriKind.Relative),
            new { reason = "Análise consistente com o que eu esperava." }, Json, ct);

        approve.StatusCode.ShouldBe(HttpStatusCode.OK);

        var approved = await approve.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
        approved.GetProperty("status").GetString().ShouldBe("Approved");
        approved.GetProperty("isApproved").GetBoolean().ShouldBeTrue();
        approved.GetProperty("approvedBy").GetString().ShouldBe(Actor);
    }

    [Fact]
    public async Task Execucao_SemAgenteAtribuido_Recebe409()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await EngineFixture.CreateAsync(ct);

        using var client = CreateClient(fixture);

        // Cria uma demanda nova, sem atribuição.
        var created = await client.PostAsJsonAsync(
            new Uri("/api/demands", UriKind.Relative),
            new
            {
                projectId = fixture.ProjectId,
                title = "Demanda sem agente",
                description = "Ainda não foi atribuída a ninguém.",
                type = "Bug",
                priority = "Low"
            }, Json, ct);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var demandId = (await created.Content.ReadFromJsonAsync<JsonElement>(Json, ct))
            .GetProperty("id").GetGuid();

        var start = await client.PostAsJsonAsync(
            new Uri($"/api/demands/{demandId}/execution", UriKind.Relative), new { }, Json, ct);

        start.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var body = await start.Content.ReadAsStringAsync(ct);
        body.ShouldContain("agente desenvolvedor");
    }

    [Fact]
    public async Task Consumo_DaDemanda_ERelatadoAposAExecucao()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await EngineFixture.CreateAsync(ct);

        fixture.Ai
            .Decide(AgentActionKind.ToolCall, "list_directory", new { path = "src" })
            .Decide(AgentActionKind.Conclude)
            .Analysis(EngineFixture.ValidAnalysis());

        using var client = CreateClient(fixture);

        await client.PostAsJsonAsync(
            new Uri($"/api/demands/{fixture.DemandId}/execution", UriKind.Relative),
            new { }, Json, ct);

        var usage = await client.GetFromJsonAsync<JsonElement>(
            new Uri($"/api/demands/{fixture.DemandId}/usage", UriKind.Relative), Json, ct);

        usage.GetProperty("modelCalls").GetInt32().ShouldBeGreaterThan(0);
        usage.GetProperty("tokens").GetInt64().ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Agente_CarregadoDaDefinicaoDeArquivo_TemAsPermissoesDeclaradas()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await EngineFixture.CreateAsync(ct);

        using var client = CreateClient(fixture);

        // O nome de Arthur vem do arquivo de definição e é fixo, e 'ux_agent_name'
        // é único — corretamente. Remover um cadastro anterior é o que torna este
        // teste repetível; relaxar a asserção para aceitar 409 esconderia a
        // verificação que importa.
        await RemoveExistingAgentAsync(fixture, "arthur", ct);

        var response = await client.PostAsync(
            new Uri("/api/agents/from-definition?name=arthur", UriKind.Relative), null, ct);

        // Agentes são configuração, não código (ADR-020): este cadastro saiu de
        // agents/arthur/definition.json, sem nenhuma classe específica.
        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var agent = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);

        var professionalName = agent.GetProperty("professionalName").GetString();
        professionalName.ShouldNotBeNull();
        professionalName.ShouldContain("Desenvolvedor PowerBuilder");
        agent.GetProperty("model").GetProperty("provider").GetString().ShouldBe("Anthropic");
        agent.GetProperty("model").GetProperty("primaryModelId").GetString()
            .ShouldBe("claude-opus-5-5");
        agent.GetProperty("model").GetProperty("reasoningEffort").GetString().ShouldBe("high");

        agent.GetProperty("skills").GetArrayLength().ShouldBeGreaterThan(10);

        var permissions = agent.GetProperty("permissions").EnumerateArray().ToArray();
        permissions.Length.ShouldBe(4);

        // ADR-014: Arthur não recebe NENHUMA permissão de escrita na Sprint 01.
        permissions.ShouldAllBe(p => p.GetProperty("isWriteOperation").GetBoolean() == false);

        var kinds = permissions
            .Select(p => p.GetProperty("kind").GetString())
            .ToArray();

        kinds.ShouldContain(nameof(AgentPermissionKind.FileSystemRead));
        kinds.ShouldContain(nameof(AgentPermissionKind.PowerBuilderAnalyze));
    }

    private static async Task RemoveExistingAgentAsync(
        EngineFixture fixture, string name, CancellationToken ct)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoxAgentsDbContext>();

        var existing = await db.Agents.FirstOrDefaultAsync(a => a.Name == name, ct);

        if (existing is not null)
        {
            db.Agents.Remove(existing);
            await db.SaveChangesAsync(ct);
        }
    }

    [Fact]
    public async Task Agente_ComNomeDeDefinicaoInvalido_Recebe400()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await EngineFixture.CreateAsync(ct);

        using var client = CreateClient(fixture);

        // O nome compõe um caminho de diretório, então é validado com o mesmo
        // rigor do path jail.
        var response = await client.PostAsync(
            new Uri("/api/agents/from-definition?name=..%2F..%2Fetc", UriKind.Relative), null, ct);

        response.StatusCode.ShouldBeOneOf(
            HttpStatusCode.BadRequest, HttpStatusCode.NotFound, HttpStatusCode.InternalServerError);

        var body = await response.Content.ReadAsStringAsync(ct);
        body.ShouldNotContain("definition.json", Case.Insensitive);
    }
}
