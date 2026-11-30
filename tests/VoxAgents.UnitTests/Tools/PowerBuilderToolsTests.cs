using System.Text.Json;
using VoxAgents.Application.Tools;
using VoxAgents.Domain.Executions;
using VoxAgents.Tools.PowerBuilder;

namespace VoxAgents.UnitTests.Tools;

/// <summary>
/// Análise estática de fontes PowerBuilder exportados.
/// </summary>
public sealed class PowerBuilderToolsTests : IDisposable
{
    private readonly PowerBuilderWorkspaceFixture _workspace = new();

    public void Dispose() => _workspace.Dispose();

    private ToolCallContext Context() => new()
    {
        AgentId = Guid.CreateVersion7(),
        DemandId = Guid.CreateVersion7(),
        ExecutionId = Guid.CreateVersion7(),
        WorkspaceRootPath = _workspace.Root,
        WorkspaceAllowsWrite = false
    };

    private static JsonElement Parse(ToolResult result)
    {
        result.ResultJson.ShouldNotBeNull();
        return JsonDocument.Parse(result.ResultJson).RootElement;
    }

    // --- Classificação de arquivos -----------------------------------------

    [Theory]
    [InlineData(".srw", PowerBuilderObjectKind.Window)]
    [InlineData(".srd", PowerBuilderObjectKind.DataWindow)]
    [InlineData(".sru", PowerBuilderObjectKind.UserObject)]
    [InlineData(".srf", PowerBuilderObjectKind.Function)]
    [InlineData(".srm", PowerBuilderObjectKind.Menu)]
    [InlineData(".srs", PowerBuilderObjectKind.Structure)]
    [InlineData(".sra", PowerBuilderObjectKind.Application)]
    [InlineData(".srp", PowerBuilderObjectKind.Pipeline)]
    [InlineData(".pbt", PowerBuilderObjectKind.Target)]
    [InlineData(".pbw", PowerBuilderObjectKind.Workspace)]
    public void KindFromExtension_ReconheceAsExtensoesDaEspecificacao(
        string extension, PowerBuilderObjectKind esperado)
    {
        PowerBuilderFileTypes.KindFromExtension(extension).ShouldBe(esperado);
    }

    [Theory]
    [InlineData("sistema.pbl")]
    [InlineData("sistema.pbd")]
    public void IsBinary_ReconheceBibliotecas(string fileName)
    {
        PowerBuilderFileTypes.IsBinary(fileName).ShouldBeTrue();
        PowerBuilderFileTypes.IsExportedSource(fileName).ShouldBeFalse();
    }

    // --- Parser de janela --------------------------------------------------

    [Fact]
    public void Analyze_Janela_IdentificaObjetoEHeranca()
    {
        var content = File.ReadAllText(
            _workspace.Path_("src", "windows", "w_cadastro_cliente.srw"));

        var analysis = PowerBuilderSourceParser.Analyze("w_cadastro_cliente.srw", content, TestContext.Current.CancellationToken);

        analysis.Kind.ShouldBe(PowerBuilderObjectKind.Window);
        analysis.ObjectName.ShouldBe("w_cadastro_cliente");
        analysis.Ancestor.ShouldBe("w_main");
        analysis.ExportComment.ShouldBe("Cadastro de clientes - manutencao");
    }

    [Fact]
    public void Analyze_Janela_IdentificaFuncoesComEscopoELinha()
    {
        var content = File.ReadAllText(
            _workspace.Path_("src", "windows", "w_cadastro_cliente.srw"));

        var analysis = PowerBuilderSourceParser.Analyze("w_cadastro_cliente.srw", content, TestContext.Current.CancellationToken);

        var nomes = analysis.Functions.Select(f => f.Name).ToArray();
        nomes.ShouldContain("of_salvar");
        nomes.ShouldContain("of_limpar");
        nomes.ShouldContain("of_valida_documento");

        var salvar = analysis.Functions.First(f => f.Name == "of_salvar");
        salvar.Scope.ShouldBe("public");
        salvar.ReturnType.ShouldBe("integer");
        salvar.LineNumber.ShouldBeGreaterThan(0);

        var privada = analysis.Functions.First(f => f.Name == "of_valida_documento");
        privada.Scope.ShouldBe("private");
        privada.ReturnType.ShouldBe("boolean");

        // Sub-rotina não tem tipo de retorno.
        analysis.Functions.First(f => f.Name == "of_limpar").ReturnType.ShouldBeNull();
    }

    [Fact]
    public void Analyze_Janela_IdentificaEventosEControles()
    {
        var content = File.ReadAllText(
            _workspace.Path_("src", "windows", "w_cadastro_cliente.srw"));

        var analysis = PowerBuilderSourceParser.Analyze("w_cadastro_cliente.srw", content, TestContext.Current.CancellationToken);

        var eventos = analysis.Events.Select(e => e.Name).ToArray();
        eventos.ShouldContain("open");
        eventos.ShouldContain("close");
        eventos.ShouldContain("clicked");

        // Bloco 'on <objeto>.<evento>' também conta.
        eventos.ShouldContain(e => e.Contains("create", StringComparison.OrdinalIgnoreCase));

        var controles = analysis.Controls.Select(c => c.Name).ToArray();
        controles.ShouldContain("dw_cliente");
        controles.ShouldContain("cb_salvar");

        analysis.Controls.First(c => c.Name == "dw_cliente").TypeName.ShouldBe("u_dw");
    }

    [Fact]
    public void Analyze_Janela_IdentificaReferenciasAOutrosObjetos()
    {
        var content = File.ReadAllText(
            _workspace.Path_("src", "windows", "w_cadastro_cliente.srw"));

        var analysis = PowerBuilderSourceParser.Analyze("w_cadastro_cliente.srw", content, TestContext.Current.CancellationToken);

        // É assim que a análise de impacto encontra o que mais pode quebrar.
        analysis.ReferencedObjects.ShouldContain("n_cst_validacao");
        analysis.ReferencedObjects.ShouldContain("w_main");

        // O próprio objeto não entra na lista de referências.
        analysis.ReferencedObjects.ShouldNotContain("w_cadastro_cliente");
    }

    [Fact]
    public void Analyze_SempreDeclaraAsLimitacoesDaAnaliseTextual()
    {
        // Omitir isto produziria análise de impacto falsamente confiante — o pior
        // resultado possível em sistema legado.
        var content = File.ReadAllText(
            _workspace.Path_("src", "windows", "w_cadastro_cliente.srw"));

        var analysis = PowerBuilderSourceParser.Analyze("w_cadastro_cliente.srw", content, TestContext.Current.CancellationToken);

        analysis.Limitations.ShouldNotBeEmpty();
        analysis.Limitations.ShouldContain(l => l.Contains("sobrecarga", StringComparison.OrdinalIgnoreCase));
        analysis.Limitations.ShouldContain(l => l.Contains("TriggerEvent", StringComparison.Ordinal));
        analysis.Limitations.ShouldContain(l => l.Contains("falsos positivos", StringComparison.OrdinalIgnoreCase));
    }

    // --- Parser de DataWindow ----------------------------------------------

    [Fact]
    public void Analyze_DataWindow_IdentificaTabelasColunasESelect()
    {
        var content = File.ReadAllText(
            _workspace.Path_("src", "datawindows", "d_cliente_lista.srd"));

        var analysis = PowerBuilderSourceParser.Analyze("d_cliente_lista.srd", content, TestContext.Current.CancellationToken);

        analysis.Kind.ShouldBe(PowerBuilderObjectKind.DataWindow);
        analysis.DataWindow.ShouldNotBeNull();

        analysis.DataWindow.Tables.ShouldContain("cliente");
        analysis.DataWindow.Tables.ShouldContain("endereco");

        analysis.DataWindow.Columns.ShouldNotBeEmpty();

        analysis.DataWindow.RetrieveStatement.ShouldNotBeNull();
        analysis.DataWindow.RetrieveStatement.ShouldStartWith("SELECT");

        // A limitação específica de DataWindow precisa aparecer.
        analysis.Limitations.ShouldContain(l => l.Contains("heurística", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_ObjetoDeUsuario_IdentificaAsFuncoesPublicas()
    {
        var content = File.ReadAllText(_workspace.Path_("src", "objects", "n_cst_validacao.sru"));

        var analysis = PowerBuilderSourceParser.Analyze("n_cst_validacao.sru", content, TestContext.Current.CancellationToken);

        analysis.Kind.ShouldBe(PowerBuilderObjectKind.UserObject);
        analysis.ObjectName.ShouldBe("n_cst_validacao");
        analysis.Ancestor.ShouldBe("nonvisualobject");

        analysis.Functions.Select(f => f.Name).ShouldContain("of_valida_cpf");
        analysis.Functions.Select(f => f.Name).ShouldContain("of_valida_cnpj");
    }

    // --- Ferramentas -------------------------------------------------------

    [Fact]
    public async Task AnalyzeTool_FonteValido_DevolveAnaliseEstruturada()
    {
        var result = await new AnalyzePowerBuilderObjectTool().ExecuteAsync(
            """{"path":"src\\windows\\w_cadastro_cliente.srw"}""",
            Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Succeeded);

        var body = Parse(result);
        body.GetProperty("objectName").GetString().ShouldBe("w_cadastro_cliente");
        body.GetProperty("ancestor").GetString().ShouldBe("w_main");

        // Enum serializado como texto, não número.
        body.GetProperty("kind").GetString().ShouldBe("Window");

        body.GetProperty("limitations").GetArrayLength().ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task AnalyzeTool_Biblioteca_ERecusadaComOrientacao()
    {
        var result = await new AnalyzePowerBuilderObjectTool().ExecuteAsync(
            """{"path":"lib\\sistema.pbl"}""", Context(), TestContext.Current.CancellationToken);

        // Recusa explícita em vez de resultado vazio, que o modelo interpretaria
        // como "objeto sem funções".
        result.Status.ShouldBe(ToolExecutionStatus.Denied);
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("ORCAScript");
    }

    [Fact]
    public async Task AnalyzeTool_ForaDoWorkspace_ERecusada()
    {
        var result = await new AnalyzePowerBuilderObjectTool().ExecuteAsync(
            """{"path":"..\\..\\windows\\system32\\drivers\\etc\\hosts"}""",
            Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Denied);
    }

    [Fact]
    public async Task ListObjectsTool_InventariaFontesERelataBinarios()
    {
        var result = await new ListPowerBuilderObjectsTool()
            .ExecuteAsync("{}", Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Succeeded);

        var body = Parse(result);
        body.GetProperty("totalObjects").GetInt32().ShouldBeGreaterThan(3);

        // Os dois binários do fixture: o .pbl e o .srw disfarçado não conta como
        // binário aqui (só a extensão é olhada), então ao menos 1.
        body.GetProperty("binariesSkipped").GetInt32().ShouldBeGreaterThanOrEqualTo(1);

        var notas = body.GetProperty("notes").EnumerateArray()
            .Select(n => n.GetString()!).ToArray();

        notas.ShouldContain(n => n.Contains("exportação", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ListObjectsTool_FiltrandoPorTipo_RestringeOInventario()
    {
        var result = await new ListPowerBuilderObjectsTool().ExecuteAsync(
            """{"kind":"DataWindow"}""", Context(), TestContext.Current.CancellationToken);

        var objetos = Parse(result).GetProperty("objects").EnumerateArray().ToArray();

        objetos.ShouldNotBeEmpty();
        objetos.ShouldAllBe(o => o.GetProperty("kind").GetString() == "DataWindow");
    }

    [Fact]
    public async Task ListObjectsTool_WorkspaceApenasComBinarios_DizQueNaoEstaVazio()
    {
        // Um agente que recebesse "zero objetos" concluiria que o projeto está
        // vazio. O projeto não está vazio: o código está dentro das bibliotecas.
        var soBinarios = Path.Combine(Path.GetTempPath(), $"voxagents-pbl-{Guid.NewGuid():N}");
        Directory.CreateDirectory(soBinarios);
        File.WriteAllBytes(Path.Combine(soBinarios, "sistema.pbl"), [0x48, 0x44, 0x52, 0x2A]);

        try
        {
            var context = Context() with { WorkspaceRootPath = soBinarios };

            var result = await new ListPowerBuilderObjectsTool()
                .ExecuteAsync("{}", context, TestContext.Current.CancellationToken);

            var body = Parse(result);
            body.GetProperty("totalObjects").GetInt32().ShouldBe(0);
            body.GetProperty("binariesSkipped").GetInt32().ShouldBe(1);

            var notas = body.GetProperty("notes").EnumerateArray()
                .Select(n => n.GetString()!).ToArray();

            notas.ShouldContain(n => n.Contains("NÃO está vazio", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(soBinarios, recursive: true);
        }
    }

    [Fact]
    public void FerramentasPowerBuilder_SaoTodasDeLeitura()
    {
        IAgentTool[] tools = [new ListPowerBuilderObjectsTool(), new AnalyzePowerBuilderObjectTool()];

        foreach (var tool in tools)
        {
            tool.Descriptor.IsWriteOperation.ShouldBeFalse();
            Should.NotThrow(() => JsonDocument.Parse(tool.Descriptor.InputSchemaJson));
            Should.NotThrow(() => JsonDocument.Parse(tool.Descriptor.OutputSchemaJson));
        }
    }
}
