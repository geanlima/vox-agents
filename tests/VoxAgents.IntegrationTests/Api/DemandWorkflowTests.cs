using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Demands;
using VoxAgents.Domain.Projects;

namespace VoxAgents.IntegrationTests.Api;

/// <summary>
/// Critérios de aceite da Fase C, verificados contra a API e o PostgreSQL reais.
///
/// Cada teste cria as próprias entidades com identificadores únicos: a suíte roda
/// contra um banco compartilhado e testes que disputam a mesma linha falham por
/// motivo errado.
/// </summary>
public sealed class DemandWorkflowTests
{
    private const string Actor = "teste-integracao";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static VoxAgentsApiFactory CreateFactory() =>
        new(TestDatabase.RequireConnectionString());

    private static HttpClient CreateClient(VoxAgentsApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-VoxAgents-Actor", Actor);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..Math.Min(40, prefix.Length + 33)];

    // --- Cadastro de agente ------------------------------------------------

    private static async Task<Guid> CreateAgentAsync(HttpClient client, CancellationToken ct)
    {
        var payload = new
        {
            name = Unique("arthur"),
            professionalName = "Arthur — Desenvolvedor PowerBuilder Sênior",
            role = "Desenvolvedor",
            seniority = nameof(AgentSeniority.Senior),
            systemInstructions = "Você investiga código PowerBuilder legado e produz análise técnica.",
            provider = nameof(AiProviderKind.Anthropic),
            primaryModelId = "claude-opus-5-5",
            reasoningEffort = "high",
            skills = new[] { new { name = "PowerBuilder", proficiencyLevel = 5, category = "Linguagem" } },
            permissions = new[] { nameof(AgentPermissionKind.FileSystemRead) }
        };

        var response = await client.PostAsJsonAsync(
            new Uri("/api/agents", UriKind.Relative), payload, Json, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
        return body.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateProjectAsync(HttpClient client, CancellationToken ct)
    {
        var payload = new
        {
            name = "Sistema legado de exemplo",
            code = Unique("pb"),
            kind = nameof(ProjectKind.PowerBuilder)
        };

        var response = await client.PostAsJsonAsync(
            new Uri("/api/projects", UriKind.Relative), payload, Json, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
        return body.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateDemandAsync(HttpClient client, Guid projectId, CancellationToken ct)
    {
        var payload = new
        {
            projectId,
            title = "CPF inválido é aceito no cadastro",
            description = "A janela de cadastro aceita CPF inválido e grava o registro.",
            type = nameof(DemandType.Bug),
            priority = nameof(DemandPriority.High),
            acceptanceCriteria = "CPF inválido deve impedir o salvamento."
        };

        var response = await client.PostAsJsonAsync(
            new Uri("/api/demands", UriKind.Relative), payload, Json, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
        return body.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Agente_ECadastradoConsultadoEListado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var agentId = await CreateAgentAsync(client, ct);

        var get = await client.GetFromJsonAsync<JsonElement>(
            new Uri($"/api/agents/{agentId}", UriKind.Relative), Json, ct);

        get.GetProperty("model").GetProperty("primaryModelId").GetString().ShouldBe("claude-opus-5-5");
        get.GetProperty("model").GetProperty("provider").GetString().ShouldBe("Anthropic");
        get.GetProperty("status").GetString().ShouldBe("Offline");
        get.GetProperty("skills").GetArrayLength().ShouldBe(1);

        // Indicadores sem histórico: as taxas são nulas, não zero (ADR-020).
        var indicadores = get.GetProperty("indicators");
        indicadores.GetProperty("demandsReceived").GetInt32().ShouldBe(0);
        indicadores.GetProperty("approvalRate").ValueKind.ShouldBe(JsonValueKind.Null);
        indicadores.GetProperty("reworkRate").ValueKind.ShouldBe(JsonValueKind.Null);

        var list = await client.GetFromJsonAsync<JsonElement>(
            new Uri("/api/agents", UriKind.Relative), Json, ct);
        list.GetArrayLength().ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Agente_SemCabecalhoDeAtor_Recebe400()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            new Uri("/api/agents", UriKind.Relative),
            new { name = "x", professionalName = "x", role = "x", seniority = "Senior",
                  systemInstructions = "x", provider = "Anthropic", primaryModelId = "claude-opus-5-5" },
            Json, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var body = await response.Content.ReadAsStringAsync(ct);
        body.ShouldContain("X-VoxAgents-Actor");
    }

    [Fact]
    public async Task Agente_ComRequisicaoInvalida_Recebe400ComDetalhePorCampo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync(
            new Uri("/api/agents", UriKind.Relative),
            new { name = "", professionalName = "x", role = "x", seniority = "Senior",
                  systemInstructions = "", provider = "Anthropic", primaryModelId = "",
                  reasoningEffort = "altíssimo" },
            Json, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
        var errors = body.GetProperty("errors");

        errors.TryGetProperty("Name", out _).ShouldBeTrue();
        errors.TryGetProperty("SystemInstructions", out _).ShouldBeTrue();
        errors.TryGetProperty("PrimaryModelId", out _).ShouldBeTrue();
        errors.TryGetProperty("ReasoningEffort", out _).ShouldBeTrue();
    }

    // --- Workspace: path jail no cadastro ----------------------------------

    [Theory]
    [InlineData("fontes/legado", "caminho relativo")]
    [InlineData(@"C:\temp\..\..\windows\system32", "travessia de diretório")]
    [InlineData(@"\\servidor\share\fontes", "caminho UNC")]
    [InlineData(@"C:\diretorio-que-nao-existe-9f3a2b", "diretório inexistente")]
    public async Task Workspace_ComCaminhoInvalido_ERecusado(string rootPath, string motivo)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var projectId = await CreateProjectAsync(client, ct);

        var response = await client.PostAsJsonAsync(
            new Uri($"/api/projects/{projectId}/workspaces", UriKind.Relative),
            new { name = "Fontes", rootPath, purpose = nameof(WorkspacePurpose.SourceReadOnly) },
            Json, ct);

        response.StatusCode.ShouldBeOneOf(HttpStatusCode.Conflict, HttpStatusCode.BadRequest);

        var body = await response.Content.ReadAsStringAsync(ct);
        body.ShouldNotBeNullOrWhiteSpace($"A recusa por {motivo} deveria explicar o motivo.");
    }

    [Fact]
    public async Task Workspace_ComCaminhoAbsolutoExistente_ECadastradoComoSomenteLeitura()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var projectId = await CreateProjectAsync(client, ct);

        var tempDir = Path.Combine(Path.GetTempPath(), $"voxagents-ws-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var response = await client.PostAsJsonAsync(
                new Uri($"/api/projects/{projectId}/workspaces", UriKind.Relative),
                new { name = "Fontes exportados", rootPath = tempDir,
                      purpose = nameof(WorkspacePurpose.SourceReadOnly) },
                Json, ct);

            response.StatusCode.ShouldBe(HttpStatusCode.Created);

            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
            body.GetProperty("purpose").GetString().ShouldBe("SourceReadOnly");

            // A escrita é derivada da finalidade, não configurável.
            body.GetProperty("allowsWrite").GetBoolean().ShouldBeFalse();

            // O caminho foi canonicalizado e não tem barra final.
            var stored = body.GetProperty("rootPath").GetString();
            stored.ShouldNotBeNull();
            stored.ShouldNotEndWith(Path.DirectorySeparatorChar.ToString());
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Workspace_NoMesmoDiretorioDuasVezes_ERecusado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var projectId = await CreateProjectAsync(client, ct);

        var tempDir = Path.Combine(Path.GetTempPath(), $"voxagents-ws-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var payload = new { name = "Fontes", rootPath = tempDir, purpose = "SourceReadOnly" };
            var uri = new Uri($"/api/projects/{projectId}/workspaces", UriKind.Relative);

            (await client.PostAsJsonAsync(uri, payload, Json, ct)).StatusCode
                .ShouldBe(HttpStatusCode.Created);

            (await client.PostAsJsonAsync(uri, payload, Json, ct)).StatusCode
                .ShouldBe(HttpStatusCode.Conflict);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    // --- Projeto: consentimento de IA externa ------------------------------

    [Fact]
    public async Task Projeto_ComecaSemAutorizacaoParaIaExternaEPrecisaDeAtoExplicito()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var projectId = await CreateProjectAsync(client, ct);

        var antes = await client.GetFromJsonAsync<JsonElement>(
            new Uri($"/api/projects/{projectId}", UriKind.Relative), Json, ct);

        antes.GetProperty("allowExternalAiProviders").GetBoolean().ShouldBeFalse();
        antes.GetProperty("externalAiAuthorizedBy").ValueKind.ShouldBe(JsonValueKind.Null);

        var response = await client.PostAsJsonAsync(
            new Uri($"/api/projects/{projectId}/external-ai", UriKind.Relative),
            new { authorize = true }, Json, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var depois = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
        depois.GetProperty("allowExternalAiProviders").GetBoolean().ShouldBeTrue();
        depois.GetProperty("externalAiAuthorizedBy").GetString().ShouldBe(Actor);
    }

    [Fact]
    public async Task Projeto_ComCodigoDuplicado_Recebe409()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var code = Unique("dup");
        var payload = new { name = "Projeto", code, kind = nameof(ProjectKind.PowerBuilder) };
        var uri = new Uri("/api/projects", UriKind.Relative);

        (await client.PostAsJsonAsync(uri, payload, Json, ct)).StatusCode
            .ShouldBe(HttpStatusCode.Created);

        (await client.PostAsJsonAsync(uri, payload, Json, ct)).StatusCode
            .ShouldBe(HttpStatusCode.Conflict);
    }

    // --- Demanda: fluxo e máquina de estados -------------------------------

    [Fact]
    public async Task Demanda_ECadastradaEDevolveTransicoesValidas()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var projectId = await CreateProjectAsync(client, ct);
        var demandId = await CreateDemandAsync(client, projectId, ct);

        var demand = await client.GetFromJsonAsync<JsonElement>(
            new Uri($"/api/demands/{demandId}", UriKind.Relative), Json, ct);

        demand.GetProperty("status").GetString().ShouldBe("Created");
        demand.GetProperty("complexity").GetString().ShouldBe("Unknown");
        demand.GetProperty("isApproved").GetBoolean().ShouldBeFalse();
        demand.GetProperty("hasAnalysis").GetBoolean().ShouldBeFalse();

        var transicoes = demand.GetProperty("allowedTransitions")
            .EnumerateArray().Select(e => e.GetString()).ToArray();

        transicoes.ShouldContain("Assigned");
        transicoes.ShouldContain("Blocked");
        transicoes.ShouldContain("Cancelled");
        transicoes.ShouldNotContain("Completed");
        transicoes.ShouldNotContain("InDevelopment");
    }

    [Fact]
    public async Task Demanda_ComTransicaoInvalida_Recebe409ComOrigemEDestino()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var projectId = await CreateProjectAsync(client, ct);
        var demandId = await CreateDemandAsync(client, projectId, ct);

        // Created → InDevelopment é um atalho que não existe.
        var response = await client.PostAsJsonAsync(
            new Uri($"/api/demands/{demandId}/status", UriKind.Relative),
            new { toStatus = nameof(DemandStatus.InDevelopment), actor = nameof(TransitionActor.Human),
                  actorId = Actor },
            Json, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var body = await response.Content.ReadAsStringAsync(ct);
        body.ShouldContain("Created");
        body.ShouldContain("InDevelopment");
    }

    [Fact]
    public async Task Demanda_AgenteTentandoAprovar_Recebe403()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var agentId = await CreateAgentAsync(client, ct);
        var projectId = await CreateProjectAsync(client, ct);
        var demandId = await CreateDemandAsync(client, projectId, ct);

        await client.PostAsJsonAsync(
            new Uri($"/api/demands/{demandId}/assignment", UriKind.Relative),
            new { developerAgentId = agentId }, Json, ct);

        await ChangeStatusAsync(client, demandId, DemandStatus.Analyzing, TransitionActor.Agent, "arthur", ct);
        await ChangeStatusAsync(client, demandId, DemandStatus.AwaitingApproval, TransitionActor.Agent, "arthur", ct);

        var response = await client.PostAsJsonAsync(
            new Uri($"/api/demands/{demandId}/status", UriKind.Relative),
            new { toStatus = nameof(DemandStatus.Approved), actor = nameof(TransitionActor.Agent),
                  actorId = "arthur" },
            Json, ct);

        // 403, não 409: a transição é possível; o ator é que não tem autoridade.
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var demand = await client.GetFromJsonAsync<JsonElement>(
            new Uri($"/api/demands/{demandId}", UriKind.Relative), Json, ct);

        demand.GetProperty("status").GetString().ShouldBe("AwaitingApproval");
        demand.GetProperty("isApproved").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Demanda_AprovacaoSemAnalise_Recebe409()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var agentId = await CreateAgentAsync(client, ct);
        var projectId = await CreateProjectAsync(client, ct);
        var demandId = await CreateDemandAsync(client, projectId, ct);

        await client.PostAsJsonAsync(
            new Uri($"/api/demands/{demandId}/assignment", UriKind.Relative),
            new { developerAgentId = agentId }, Json, ct);

        await ChangeStatusAsync(client, demandId, DemandStatus.Analyzing, TransitionActor.Agent, "arthur", ct);
        await ChangeStatusAsync(client, demandId, DemandStatus.AwaitingApproval, TransitionActor.Agent, "arthur", ct);

        var response = await client.PostAsJsonAsync(
            new Uri($"/api/demands/{demandId}/approval", UriKind.Relative),
            new { reason = "parece ok" }, Json, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var body = await response.Content.ReadAsStringAsync(ct);
        body.ShouldContain("análise");
    }

    [Fact]
    public async Task Demanda_ConclusaoSemCaminhoCompleto_Recebe409()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var projectId = await CreateProjectAsync(client, ct);
        var demandId = await CreateDemandAsync(client, projectId, ct);

        var response = await client.PostAsJsonAsync(
            new Uri($"/api/demands/{demandId}/completion", UriKind.Relative),
            new { reason = "concluir direto" }, Json, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var demand = await client.GetFromJsonAsync<JsonElement>(
            new Uri($"/api/demands/{demandId}", UriKind.Relative), Json, ct);

        demand.GetProperty("status").GetString().ShouldNotBe("Completed");
    }

    [Fact]
    public async Task Demanda_TodaTransicaoGeraHistoricoComOrigemDestinoEAtor()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var agentId = await CreateAgentAsync(client, ct);
        var projectId = await CreateProjectAsync(client, ct);
        var demandId = await CreateDemandAsync(client, projectId, ct);

        await client.PostAsJsonAsync(
            new Uri($"/api/demands/{demandId}/assignment", UriKind.Relative),
            new { developerAgentId = agentId }, Json, ct);

        await ChangeStatusAsync(client, demandId, DemandStatus.Analyzing, TransitionActor.Agent, "arthur", ct);
        await ChangeStatusAsync(client, demandId, DemandStatus.Blocked, TransitionActor.Agent, "arthur", ct,
            "Falta acesso ao banco de homologação.");

        var history = await client.GetFromJsonAsync<JsonElement>(
            new Uri($"/api/demands/{demandId}/history", UriKind.Relative), Json, ct);

        var registros = history.EnumerateArray().ToArray();

        // Criação, atribuição, análise, bloqueio.
        registros.Length.ShouldBe(4);

        registros[0].GetProperty("fromStatus").ValueKind.ShouldBe(JsonValueKind.Null);
        registros[0].GetProperty("toStatus").GetString().ShouldBe("Created");

        registros[1].GetProperty("fromStatus").GetString().ShouldBe("Created");
        registros[1].GetProperty("toStatus").GetString().ShouldBe("Assigned");
        registros[1].GetProperty("actor").GetString().ShouldBe("Human");

        registros[3].GetProperty("toStatus").GetString().ShouldBe("Blocked");
        registros[3].GetProperty("actor").GetString().ShouldBe("Agent");
        registros[3].GetProperty("actorId").GetString().ShouldBe("arthur");

        var motivo = registros[3].GetProperty("reason").GetString();
        motivo.ShouldNotBeNull();
        motivo.ShouldContain("Falta acesso ao banco de homologação.");
    }

    [Fact]
    public async Task Demanda_BloqueioSemMotivo_Recebe400()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var projectId = await CreateProjectAsync(client, ct);
        var demandId = await CreateDemandAsync(client, projectId, ct);

        var response = await client.PostAsJsonAsync(
            new Uri($"/api/demands/{demandId}/status", UriKind.Relative),
            new { toStatus = nameof(DemandStatus.Blocked), actor = nameof(TransitionActor.Human),
                  actorId = Actor },
            Json, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var body = await response.Content.ReadAsStringAsync(ct);
        body.ShouldContain("motivo");
    }

    [Fact]
    public async Task Demanda_AtribuicaoAoMesmoAgenteComoTester_Recebe400()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var agentId = await CreateAgentAsync(client, ct);
        var projectId = await CreateProjectAsync(client, ct);
        var demandId = await CreateDemandAsync(client, projectId, ct);

        var response = await client.PostAsJsonAsync(
            new Uri($"/api/demands/{demandId}/assignment", UriKind.Relative),
            new { developerAgentId = agentId, testerAgentId = agentId }, Json, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var body = await response.Content.ReadAsStringAsync(ct);
        body.ShouldContain("independente");
    }

    [Fact]
    public async Task Demanda_EmProjetoInexistente_Recebe404()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync(
            new Uri("/api/demands", UriKind.Relative),
            new { projectId = Guid.CreateVersion7(), title = "t", description = "d",
                  type = nameof(DemandType.Bug), priority = nameof(DemandPriority.Low) },
            Json, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static async Task ChangeStatusAsync(
        HttpClient client,
        Guid demandId,
        DemandStatus to,
        TransitionActor actor,
        string actorId,
        CancellationToken ct,
        string? reason = null)
    {
        var response = await client.PostAsJsonAsync(
            new Uri($"/api/demands/{demandId}/status", UriKind.Relative),
            new { toStatus = to.ToString(), actor = actor.ToString(), actorId, reason },
            Json, ct);

        response.StatusCode.ShouldBe(
            HttpStatusCode.OK,
            $"Transição para '{to}' falhou: {await response.Content.ReadAsStringAsync(ct)}");
    }
}
