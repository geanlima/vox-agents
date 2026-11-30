using System.Text.Json;
using VoxAgents.Application.Tools;
using VoxAgents.Domain.Agents;
using VoxAgents.Domain.Executions;
using VoxAgents.Tools.FileSystem;

namespace VoxAgents.UnitTests.Tools;

/// <summary>
/// As quatro ferramentas de leitura e o portão de binário, sobre um workspace
/// real com fontes no formato de export do PowerBuilder.
/// </summary>
public sealed class FileSystemToolsTests : IDisposable
{
    private readonly PowerBuilderWorkspaceFixture _workspace = new();

    public void Dispose() => _workspace.Dispose();

    private ToolCallContext Context(bool allowsWrite = false) => new()
    {
        AgentId = Guid.CreateVersion7(),
        DemandId = Guid.CreateVersion7(),
        ExecutionId = Guid.CreateVersion7(),
        WorkspaceRootPath = _workspace.Root,
        WorkspaceAllowsWrite = allowsWrite
    };

    private static JsonElement Parse(ToolResult result)
    {
        result.ResultJson.ShouldNotBeNull();
        return JsonDocument.Parse(result.ResultJson).RootElement;
    }

    // --- Descritores -------------------------------------------------------

    [Fact]
    public void TodasAsFerramentas_DeclaramSchemaDeEntradaEDeSaida()
    {
        IAgentTool[] tools =
        [
            new ListDirectoryTool(), new FindFilesTool(), new ReadFileTool(), new SearchContentTool()
        ];

        foreach (var tool in tools)
        {
            var d = tool.Descriptor;

            d.Name.ShouldNotBeNullOrWhiteSpace();
            d.Description.ShouldNotBeNullOrWhiteSpace();

            // Schema de saída é exigido pela especificação, e precisa ser JSON
            // válido para servir de algo.
            Should.NotThrow(() => JsonDocument.Parse(d.InputSchemaJson), $"{d.Name}: entrada");
            Should.NotThrow(() => JsonDocument.Parse(d.OutputSchemaJson), $"{d.Name}: saída");

            d.Timeout.ShouldBeGreaterThan(TimeSpan.Zero);
            d.IsWriteOperation.ShouldBeFalse($"{d.Name} não deveria escrever na Sprint 01.");
        }
    }

    [Fact]
    public void ReadFileESearchContent_NaoColocamConteudoNaAuditoria()
    {
        // O resultado dessas duas é código do cliente. Auditar o conteúdo
        // integral espalharia fonte de terceiro pela trilha de auditoria.
        new ReadFileTool().Descriptor.AuditPolicy.ShouldBe(ToolAuditPolicy.ParametersOnly);
        new SearchContentTool().Descriptor.AuditPolicy.ShouldBe(ToolAuditPolicy.ParametersOnly);
    }

    // --- list_directory ----------------------------------------------------

    [Fact]
    public async Task ListDirectory_NaRaiz_ListaSubdiretorios()
    {
        var result = await new ListDirectoryTool()
            .ExecuteAsync("{}", Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Succeeded);

        var body = Parse(result);
        body.GetProperty("directoryCount").GetInt32().ShouldBe(2);

        var names = body.GetProperty("entries").EnumerateArray()
            .Select(e => e.GetProperty("name").GetString()).ToArray();

        names.ShouldContain("src");
        names.ShouldContain("lib");
    }

    [Fact]
    public async Task ListDirectory_ForaDoWorkspace_ERecusado()
    {
        var result = await new ListDirectoryTool().ExecuteAsync(
            """{"path":"..\\..\\windows"}""", Context(), TestContext.Current.CancellationToken);

        // Recusa de segurança, não erro: o modelo deve parar de tentar.
        result.Status.ShouldBe(ToolExecutionStatus.Denied);
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("travessia");
    }

    [Fact]
    public async Task ListDirectory_DiretorioInexistente_ENotFound()
    {
        var result = await new ListDirectoryTool().ExecuteAsync(
            """{"path":"nao-existe"}""", Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.NotFound);
    }

    // --- find_files --------------------------------------------------------

    [Fact]
    public async Task FindFiles_PorExtensao_EncontraOsFontes()
    {
        var result = await new FindFilesTool().ExecuteAsync(
            """{"pattern":"*.srw"}""", Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Succeeded);

        var matches = Parse(result).GetProperty("matches").EnumerateArray()
            .Select(m => m.GetString()!).ToArray();

        matches.ShouldContain(m => m.EndsWith("w_cadastro_cliente.srw", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(@"..\*.txt")]
    [InlineData("../*")]
    [InlineData(@"sub\*.srw")]
    public async Task FindFiles_PadraoComSeparadorOuTravessia_ERecusado(string pattern)
    {
        // Um glob com separador permitiria sair da raiz da busca.
        var result = await new FindFilesTool().ExecuteAsync(
            JsonSerializer.Serialize(new { pattern }),
            Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Denied);
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("separador de diretório");
    }

    // --- read_file ---------------------------------------------------------

    [Fact]
    public async Task ReadFile_FonteDeJanela_DevolveConteudoEEncoding()
    {
        var result = await new ReadFileTool().ExecuteAsync(
            """{"path":"src\\windows\\w_cadastro_cliente.srw"}""",
            Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Succeeded);

        var body = Parse(result);
        body.GetProperty("encoding").GetString().ShouldBe("utf-8");
        body.GetProperty("content").GetString()!.ShouldContain("global type w_cadastro_cliente from w_main");
        body.GetProperty("totalLines").GetInt32().ShouldBeGreaterThan(50);
    }

    [Fact]
    public async Task ReadFile_ComFaixaDeLinhas_DevolveApenasOTrecho()
    {
        var result = await new ReadFileTool().ExecuteAsync(
            """{"path":"src\\windows\\w_cadastro_cliente.srw","startLine":1,"lineCount":2}""",
            Context(), TestContext.Current.CancellationToken);

        var body = Parse(result);
        body.GetProperty("returnedLines").GetInt32().ShouldBe(2);
        body.GetProperty("truncated").GetBoolean().ShouldBeTrue();
        body.GetProperty("content").GetString()!.ShouldStartWith("$PBExportHeader$");
    }

    [Fact]
    public async Task ReadFile_FonteUtf16_PreservaAcentuacaoEInformaOEncoding()
    {
        // Preservação de encoding é requisito da especificação. Lido como UTF-8,
        // este arquivo sairia intercalado com nulos.
        var result = await new ReadFileTool().ExecuteAsync(
            """{"path":"src\\objects\\f_calcula_juros.srf"}""",
            Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Succeeded);

        var body = Parse(result);
        body.GetProperty("encoding").GetString().ShouldBe("utf-16le-bom");

        var content = body.GetProperty("content").GetString()!;
        content.ShouldContain("ação, mês, cálculo");
        content.ShouldNotContain("\0");
    }

    [Fact]
    public async Task ReadFile_BibliotecaPbl_ERecusadaPelaExtensao()
    {
        var result = await new ReadFileTool().ExecuteAsync(
            """{"path":"lib\\sistema.pbl"}""", Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Denied);
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("binário");
        result.Message.ShouldContain("ORCAScript");
    }

    [Fact]
    public async Task ReadFile_PblRenomeadoParaSrw_ERecusadoPelaAssinatura()
    {
        // Renomear um arquivo é trivial. Por isso a recusa é por extensão E por
        // assinatura: 48 44 52 2A ("HDR*"), confirmada em um PBL do PB 22.
        var result = await new ReadFileTool().ExecuteAsync(
            """{"path":"src\\objects\\disfarcado.srw"}""",
            Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Denied);
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("HDR*");
        result.Message.ShouldContain("independentemente da extensão");
    }

    [Fact]
    public async Task ReadFile_SemPath_FalhaComMensagemClara()
    {
        var result = await new ReadFileTool()
            .ExecuteAsync("{}", Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Failed);
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("'path'");
    }

    [Fact]
    public async Task ReadFile_ParametroDesconhecido_ERejeitado()
    {
        // Parâmetro a mais costuma significar que o modelo chamou outra coisa.
        var result = await new ReadFileTool().ExecuteAsync(
            """{"path":"src\\sistema.pbt","inventado":true}""",
            Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Failed);
    }

    // --- search_content ----------------------------------------------------

    [Fact]
    public async Task SearchContent_TextoLiteral_EncontraComArquivoELinha()
    {
        var result = await new SearchContentTool().ExecuteAsync(
            """{"pattern":"of_valida_documento"}""",
            Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Succeeded);

        var body = Parse(result);
        body.GetProperty("totalMatches").GetInt32().ShouldBeGreaterThan(1);

        var first = body.GetProperty("matches").EnumerateArray().First();
        first.GetProperty("relativePath").GetString()!.ShouldEndWith("w_cadastro_cliente.srw");
        first.GetProperty("lineNumber").GetInt32().ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task SearchContent_FiltrandoPorExtensao_RestringeABusca()
    {
        var result = await new SearchContentTool().ExecuteAsync(
            """{"pattern":"function","extensions":[".sru"]}""",
            Context(), TestContext.Current.CancellationToken);

        var matches = Parse(result).GetProperty("matches").EnumerateArray().ToArray();

        matches.ShouldNotBeEmpty();
        matches.ShouldAllBe(m => m.GetProperty("relativePath").GetString()!.EndsWith(".sru"));
    }

    [Fact]
    public async Task SearchContent_PadraoPatologico_ERecusadoEmVezDeTravar()
    {
        // Retrovisor não é suportado pelo motor sem retrocesso. Recusar é melhor
        // que executar em modo vulnerável: o padrão vem do modelo, que é entrada
        // não confiável, e retrocesso catastrófico travaria o Worker.
        var result = await new SearchContentTool().ExecuteAsync(
            """{"pattern":"(a+)+\\1","isRegex":true}""",
            Context(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ToolExecutionStatus.Failed);
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("sem retrocesso");
    }

    [Fact]
    public async Task SearchContent_NaoLeBinarios()
    {
        // O PBL de teste tem "PowerBuilder" em UTF-16 no cabeçalho. Se a busca
        // lesse binário, este padrão casaria.
        var result = await new SearchContentTool().ExecuteAsync(
            """{"pattern":"PowerBuilder"}""", Context(), TestContext.Current.CancellationToken);

        var body = Parse(result);

        var paths = body.GetProperty("matches").EnumerateArray()
            .Select(m => m.GetProperty("relativePath").GetString()!).ToArray();

        paths.ShouldNotContain(p => p.EndsWith(".pbl", StringComparison.OrdinalIgnoreCase));
        paths.ShouldNotContain(p => p.EndsWith("disfarcado.srw", StringComparison.OrdinalIgnoreCase));
    }

    // --- Portão de binário -------------------------------------------------

    [Theory]
    [InlineData("lib/sistema.pbl")]
    [InlineData("src/objects/disfarcado.srw")]
    public void SourceFileGate_Binario_ERecusado(string relativePath)
    {
        var inspection = SourceFileGate.Inspect(
            Path.Combine(_workspace.Root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        inspection.IsReadableText.ShouldBeFalse();
        inspection.Rejection.ShouldBe(FileRejectionReason.OpaqueBinary);
    }

    [Fact]
    public void SourceFileGate_ArquivoInexistente_ENotFound()
    {
        var inspection = SourceFileGate.Inspect(Path.Combine(_workspace.Root, "nada.srw"));

        inspection.Rejection.ShouldBe(FileRejectionReason.NotFound);
    }

    [Theory]
    [InlineData("src/sistema.pbt", "utf-8")]
    [InlineData("src/objects/f_calcula_juros.srf", "utf-16le-bom")]
    public void SourceFileGate_DetectaOEncoding(string relativePath, string esperado)
    {
        var inspection = SourceFileGate.Inspect(
            Path.Combine(_workspace.Root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        inspection.IsReadableText.ShouldBeTrue();
        inspection.EncodingName.ShouldBe(esperado);
    }

    [Fact]
    public void PermissoesExigidas_SaoTodasDeLeitura()
    {
        // ADR-014: na Sprint 01, nenhuma ferramenta de escrita é registrada. A
        // garantia é por ausência de capacidade, não por instrução ao modelo.
        IAgentTool[] tools =
        [
            new ListDirectoryTool(), new FindFilesTool(), new ReadFileTool(), new SearchContentTool()
        ];

        foreach (var tool in tools)
        {
            AgentPermissions.IsWriteOperation(tool.Descriptor.RequiredPermission)
                .ShouldBeFalse($"{tool.Descriptor.Name} exige permissão de escrita.");
        }
    }
}
