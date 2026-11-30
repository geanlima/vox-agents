using Microsoft.Extensions.Time.Testing;
using VoxAgents.Application.Ai;
using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Auditing;

namespace VoxAgents.UnitTests.Ai;

/// <summary>
/// Orquestração de uma chamada ao modelo: gate de orçamento, conformidade da
/// resposta, re-solicitação e registro de custo.
///
/// Nenhum teste aqui toca a rede nem gasta um centavo.
/// </summary>
public sealed class AiCompletionServiceTests
{
    private static readonly Guid DemandId = Guid.CreateVersion7();
    private static readonly Guid AgentId = Guid.CreateVersion7();
    private static readonly Guid ExecutionId = Guid.CreateVersion7();

    private const string Schema = """
        {
          "type": "object",
          "properties": { "status": { "type": "string" }, "confidence": { "type": "integer" } },
          "required": ["status", "confidence"],
          "additionalProperties": false
        }
        """;

    private sealed record Harness(
        AiCompletionService Service,
        FakeAiProvider Provider,
        FakeBudgetGate Gate,
        FakeUsageWriter Usage,
        FakeAuditTrail Audit);

    private static Harness Build(FakeAiProvider provider, FakeBudgetGate? gate = null)
    {
        var budgetGate = gate ?? new FakeBudgetGate();
        var usage = new FakeUsageWriter();
        var audit = new FakeAuditTrail();

        var service = new AiCompletionService(
            new FakeProviderRegistry(provider),
            budgetGate,
            new FakeModelPricing(),
            usage,
            audit,
            new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero)));

        return new Harness(service, provider, budgetGate, usage, audit);
    }

    private static AiStructuredRequest<ProbeAnswer> Request(
        Func<ProbeAnswer, IReadOnlyList<string>>? validate = null) => new()
    {
        DemandId = DemandId,
        AgentId = AgentId,
        ExecutionId = ExecutionId,
        Provider = AiProviderKind.Anthropic,
        ModelId = "claude-opus-5-5",
        SystemInstructions = "Você responde apenas com o JSON pedido.",
        Prompt = "Responda com status e confiança.",
        MaxOutputTokens = 1024,
        ReasoningEffort = "high",
        Schema = new AiJsonSchema("probe", Schema),
        Validate = validate
    };

    // --- Caminho feliz -----------------------------------------------------

    [Fact]
    public async Task CompleteAsync_RespostaConforme_DevolveObjetoNaPrimeiraTentativa()
    {
        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("""{"status":"ok","confidence":90}""")));

        var result = await harness.Service.CompleteAsync(
            Request(), TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeTrue();
        result.Value.ShouldNotBeNull();
        result.Value.Status.ShouldBe("ok");
        result.Value.Confidence.ShouldBe(90);
        result.Attempts.ShouldBe(1);
        result.ValidationErrors.ShouldBeEmpty();
        harness.Provider.CallCount.ShouldBe(1);
    }

    [Fact]
    public async Task CompleteAsync_CalculaCustoSeparandoCache()
    {
        // Preços do teste: 10 entrada, 100 saída, 1 cache, por milhão.
        // 1.000.000 de entrada + 100.000 de saída + 500.000 de cache
        //   = 10,00 + 10,00 + 0,50 = 20,50
        var completion = FakeAiProvider.Success("""{"status":"ok","confidence":1}""") with
        {
            Usage = new AiTokenUsage(1_000_000, 100_000, 500_000, 0)
        };

        var harness = Build(new FakeAiProvider(AiProviderKind.Anthropic, completion));

        var result = await harness.Service.CompleteAsync(
            Request(), TestContext.Current.CancellationToken);

        result.TotalCost.ShouldBe(20.50m);
        result.Currency.ShouldBe("USD");

        // Tokens de cache não entram como tokens de entrada: somá-los inflaria
        // o custo e o gate de orçamento bloquearia execuções que cabem.
        result.TotalUsage.InputTokens.ShouldBe(1_000_000);
        result.TotalUsage.CachedInputTokens.ShouldBe(500_000);
    }

    [Fact]
    public async Task CompleteAsync_RegistraConsumoComVersaoDaTabelaDePrecos()
    {
        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("""{"status":"ok","confidence":1}""")));

        await harness.Service.CompleteAsync(Request(), TestContext.Current.CancellationToken);

        var usage = harness.Usage.Recorded.ShouldHaveSingleItem();
        usage.DemandId.ShouldBe(DemandId);
        usage.AgentId.ShouldBe(AgentId);
        usage.ExecutionId.ShouldBe(ExecutionId);
        usage.Provider.ShouldBe(AiProviderKind.Anthropic);

        // Sem a versão da tabela, um custo histórico poderia ser reinterpretado
        // com preço novo e virar um número falso.
        usage.PricingVersion.ShouldBe("teste");
    }

    [Fact]
    public async Task CompleteAsync_RepassaEsforcoEEsquemaAoProvedor()
    {
        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("""{"status":"ok","confidence":1}""")));

        await harness.Service.CompleteAsync(Request(), TestContext.Current.CancellationToken);

        var sent = harness.Provider.Requests.ShouldHaveSingleItem();
        sent.ReasoningEffort.ShouldBe("high");
        sent.ResponseSchema.ShouldNotBeNull();
        sent.ResponseSchema.Name.ShouldBe("probe");
        sent.MaxOutputTokens.ShouldBe(1024);
    }

    // --- Conformidade e re-solicitação -------------------------------------

    [Fact]
    public async Task CompleteAsync_RespostaNaoConforme_ResolicitaEAceitaASegunda()
    {
        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("isto não é JSON"),
            FakeAiProvider.Success("""{"status":"ok","confidence":70}""")));

        var result = await harness.Service.CompleteAsync(
            Request(), TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeTrue();
        result.Attempts.ShouldBe(2);
        harness.Provider.CallCount.ShouldBe(2);

        // A segunda requisição realimenta o problema: repetir o mesmo pedido
        // raramente produz resposta diferente.
        var segunda = harness.Provider.Requests[1];
        segunda.Messages.Count.ShouldBeGreaterThan(1);
        segunda.Messages[^1].Content.ShouldContain("não foi aceita");
    }

    [Fact]
    public async Task CompleteAsync_CampoNaoPrevistoNoSchema_ETratadoComoNaoConformidade()
    {
        // Campo a mais costuma significar que o modelo respondeu outra coisa.
        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("""{"status":"ok","confidence":1,"extra":"surpresa"}"""),
            FakeAiProvider.Success("""{"status":"ok","confidence":1}""")));

        var result = await harness.Service.CompleteAsync(
            Request(), TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeTrue();
        result.Attempts.ShouldBe(2);
    }

    [Fact]
    public async Task CompleteAsync_TresRespostasNaoConformes_FalhaDeFormaExplicita()
    {
        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("lixo")));

        var result = await harness.Service.CompleteAsync(
            Request(), TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeFalse();
        result.Value.ShouldBeNull();
        harness.Provider.CallCount.ShouldBe(AiCompletionService.MaxAttempts);

        result.FailureReason.ShouldNotBeNull();
        result.FailureReason.ShouldContain("3 tentativas");
        result.ValidationErrors.ShouldNotBeEmpty();

        harness.Audit.Entries.ShouldContain(e =>
            e.Action == "ModelCallFailed" && e.Outcome == AuditOutcome.Failed);
    }

    [Fact]
    public async Task CompleteAsync_JsonValidoMasReprovadoPelaValidacaoDeDominio_Resolicita()
    {
        // Schema verifica forma; validação de domínio verifica sentido.
        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("""{"status":"ok","confidence":500}"""),
            FakeAiProvider.Success("""{"status":"ok","confidence":80}""")));

        var result = await harness.Service.CompleteAsync(
            Request(a => a.Confidence is < 0 or > 100
                ? ["confidence deve estar entre 0 e 100."]
                : []),
            TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeTrue();
        result.Value!.Confidence.ShouldBe(80);
        result.Attempts.ShouldBe(2);

        harness.Provider.Requests[1].Messages[^1].Content
            .ShouldContain("confidence deve estar entre 0 e 100.");
    }

    // --- Recusa e truncamento ----------------------------------------------

    [Fact]
    public async Task CompleteAsync_RecusaDoProvedor_NaoInsiste()
    {
        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Refused("cyber"),
            FakeAiProvider.Success("""{"status":"ok","confidence":1}""")));

        var result = await harness.Service.CompleteAsync(
            Request(), TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeFalse();
        result.LastStatus.ShouldBe(AiCompletionStatus.Refused);

        // Insistir em uma recusa de classificador não resolve e custa.
        harness.Provider.CallCount.ShouldBe(1);

        result.FailureReason.ShouldNotBeNull();
        result.FailureReason.ShouldContain("recusou");
        result.FailureReason.ShouldContain("cyber");
    }

    [Fact]
    public async Task CompleteAsync_RespostaTruncada_TentaNovamente()
    {
        // Truncamento, diferente de recusa, pode se resolver numa nova tentativa.
        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Truncated("""{"status":"o"""),
            FakeAiProvider.Success("""{"status":"ok","confidence":1}""")));

        var result = await harness.Service.CompleteAsync(
            Request(), TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeTrue();
        harness.Provider.CallCount.ShouldBe(2);
    }

    [Fact]
    public async Task CompleteAsync_FalhaDoProvedor_NaoVazaDetalheInterno()
    {
        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Failed("Falha na chamada ao provedor Anthropic (HttpRequestException).")));

        var result = await harness.Service.CompleteAsync(
            Request(), TestContext.Current.CancellationToken);

        result.Succeeded.ShouldBeFalse();
        result.FailureReason.ShouldNotBeNull();
        result.FailureReason.ShouldNotContain("api.anthropic.com");
        result.FailureReason.ShouldNotContain("sk-");
    }

    // --- Gate de orçamento -------------------------------------------------

    [Fact]
    public async Task CompleteAsync_OrcamentoEsgotado_NaoChamaOProvedor()
    {
        var provider = new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("""{"status":"ok","confidence":1}"""));

        var harness = Build(provider, new FakeBudgetGate(allow: false, BudgetLimit.Cost));

        var ex = await Should.ThrowAsync<AiBudgetExceededException>(
            () => harness.Service.CompleteAsync(Request(), TestContext.Current.CancellationToken));

        ex.Decision.ExceededLimit.ShouldBe(BudgetLimit.Cost);

        // O ponto central do ADR-013: a verificação é preventiva, não relatório.
        provider.CallCount.ShouldBe(0);
        harness.Usage.Recorded.ShouldBeEmpty();

        harness.Audit.Entries.ShouldContain(e =>
            e.Action == "ModelCallBlockedByBudget" && e.Outcome == AuditOutcome.Denied);
    }

    [Fact]
    public async Task CompleteAsync_ConsultaOGateAntesDeCadaTentativa()
    {
        var gate = new FakeBudgetGate();

        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("lixo")), gate);

        await harness.Service.CompleteAsync(Request(), TestContext.Current.CancellationToken);

        // Uma nova tentativa custa dinheiro igual à primeira.
        gate.EvaluationCount.ShouldBe(AiCompletionService.MaxAttempts);
    }

    [Fact]
    public async Task CompleteAsync_OrcamentoEsgotaNoMeio_InterrompeEMantemOJaRegistrado()
    {
        var gate = new FakeBudgetGate { DenyAfter = 1 };

        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("lixo")), gate);

        await Should.ThrowAsync<AiBudgetExceededException>(
            () => harness.Service.CompleteAsync(Request(), TestContext.Current.CancellationToken));

        // A primeira tentativa aconteceu e foi cobrada; o registro dela permanece.
        harness.Usage.Recorded.Count.ShouldBe(1);
    }

    [Fact]
    public async Task CompleteAsync_RegistraConsumoMesmoEmTentativaMalsucedida()
    {
        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("lixo")));

        await harness.Service.CompleteAsync(Request(), TestContext.Current.CancellationToken);

        // Tentativa malsucedida também foi cobrada. Esconder isso falsearia o custo.
        harness.Usage.Recorded.Count.ShouldBe(AiCompletionService.MaxAttempts);
    }

    [Fact]
    public async Task CompleteAsync_EstimaTokensDeEntradaParaOGate()
    {
        var gate = new FakeBudgetGate();

        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("""{"status":"ok","confidence":1}""")), gate);

        await harness.Service.CompleteAsync(Request(), TestContext.Current.CancellationToken);

        var evaluation = gate.Evaluations.ShouldHaveSingleItem();
        evaluation.EstimatedInputTokens.ShouldBeGreaterThan(0);
        evaluation.MaxOutputTokens.ShouldBe(1024);
        evaluation.ModelId.ShouldBe("claude-opus-5-5");
        evaluation.Provider.ShouldBe(AiProviderKind.Anthropic);
    }

    // --- Múltiplos provedores (critério de aceite 7) -----------------------

    [Fact]
    public async Task CompleteAsync_DoisAgentesComProvedoresDiferentes_UsamAdaptadoresDistintos()
    {
        var anthropic = new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("""{"status":"claude","confidence":95}"""));

        var local = new FakeAiProvider(
            AiProviderKind.LocalModel,
            FakeAiProvider.Success("""{"status":"local","confidence":40}"""));

        var service = new AiCompletionService(
            new FakeProviderRegistry(anthropic, local),
            new FakeBudgetGate(),
            new FakeModelPricing(),
            new FakeUsageWriter(),
            new FakeAuditTrail(),
            new FakeTimeProvider());

        var ct = TestContext.Current.CancellationToken;

        var caro = await service.CompleteAsync(Request() with
        {
            Provider = AiProviderKind.Anthropic,
            ModelId = "claude-opus-5-5"
        }, ct);

        var barato = await service.CompleteAsync(Request() with
        {
            Provider = AiProviderKind.LocalModel,
            ModelId = "llama-local"
        }, ct);

        caro.Value!.Status.ShouldBe("claude");
        barato.Value!.Status.ShouldBe("local");

        anthropic.CallCount.ShouldBe(1);
        local.CallCount.ShouldBe(1);
    }

    [Fact]
    public async Task CompleteAsync_ProvedorNaoRegistrado_FalhaComMensagemAcionavel()
    {
        var harness = Build(new FakeAiProvider(
            AiProviderKind.Anthropic,
            FakeAiProvider.Success("{}")));

        var ex = await Should.ThrowAsync<AiProviderUnavailableException>(
            () => harness.Service.CompleteAsync(
                Request() with { Provider = AiProviderKind.GoogleGemini },
                TestContext.Current.CancellationToken));

        ex.Kind.ShouldBe(AiProviderKind.GoogleGemini);
    }
}
