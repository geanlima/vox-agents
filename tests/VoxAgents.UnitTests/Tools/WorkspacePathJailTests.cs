using System.Diagnostics;
using VoxAgents.Tools.FileSystem;

namespace VoxAgents.UnitTests.Tools;

/// <summary>
/// Testes de escape do path jail.
///
/// Todos operam sobre o sistema de arquivos **real**, com diretórios e links
/// reais. Um dublê não prova que uma junction é barrada: ele prova que o dublê
/// diz que é. O que precisa ser verificado aqui é o comportamento diante do
/// sistema de arquivos de verdade.
///
/// Cada caso corresponde a um vetor de escape documentado em docs/SECURITY.md.
/// </summary>
public sealed class WorkspacePathJailTests : IDisposable
{
    private readonly string _root;
    private readonly string _outside;

    /// <summary>
    /// Junctions criadas pelo teste, removidas primeiro na limpeza.
    ///
    /// Apagar recursivamente uma árvore que contém junction é operação delicada:
    /// o link precisa ser removido como link, não atravessado. Remover a junction
    /// antes de apagar a árvore mantém a limpeza contida no diretório temporário.
    /// </summary>
    private readonly List<string> _junctions = [];

    public WorkspacePathJailTests()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), $"voxagents-jail-{Guid.NewGuid():N}");

        _root = Path.Combine(baseDir, "workspace");
        _outside = Path.Combine(baseDir, "fora");

        Directory.CreateDirectory(Path.Combine(_root, "src", "windows"));
        Directory.CreateDirectory(_outside);

        File.WriteAllText(Path.Combine(_root, "src", "windows", "w_cliente.srw"), "conteudo");
        File.WriteAllText(Path.Combine(_outside, "segredo.txt"), "nao deve ser lido");
    }

    public void Dispose()
    {
        // Links primeiro, como links. Só depois a árvore.
        foreach (var junction in _junctions)
        {
            try
            {
                if (Directory.Exists(junction))
                {
                    Directory.Delete(junction, recursive: false);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Limpeza é conveniência, não parte do teste.
            }
        }

        var baseDir = Path.GetDirectoryName(_root);

        if (baseDir is not null && Directory.Exists(baseDir))
        {
            try
            {
                Directory.Delete(baseDir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Idem.
            }
        }
    }

    // --- Casos válidos -----------------------------------------------------

    [Fact]
    public void Resolve_CaminhoRelativoDentroDoWorkspace_EPermitido()
    {
        var resolved = WorkspacePathJail.Resolve(_root, @"src\windows\w_cliente.srw");

        resolved.FullPath.ShouldBe(Path.Combine(_root, "src", "windows", "w_cliente.srw"));
        resolved.RelativePath.ShouldBe(Path.Combine("src", "windows", "w_cliente.srw"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("   ")]
    public void Resolve_VazioOuPonto_EAPropriaRaiz(string pedido)
    {
        var resolved = WorkspacePathJail.Resolve(_root, pedido);

        resolved.FullPath.ShouldBe(_root);
        resolved.RelativePath.ShouldBeEmpty();
    }

    [Fact]
    public void Resolve_SeparadorMisto_ECanonicalizado()
    {
        var resolved = WorkspacePathJail.Resolve(_root, "src/windows\\w_cliente.srw");

        resolved.RelativePath.ShouldBe(Path.Combine("src", "windows", "w_cliente.srw"));
    }

    [Fact]
    public void Resolve_TravessiaQueVoltaParaDentro_EPermitida()
    {
        // 'src/../src' resolve para dentro. Recusar isto seria rigor sem ganho:
        // a canonicalização já provou que o destino está contido.
        var resolved = WorkspacePathJail.Resolve(_root, @"src\..\src\windows");

        resolved.FullPath.ShouldBe(Path.Combine(_root, "src", "windows"));
    }

    [Fact]
    public void Resolve_CaminhoAbsolutoDentroDoWorkspace_EPermitido()
    {
        var absoluto = Path.Combine(_root, "src", "windows", "w_cliente.srw");

        WorkspacePathJail.Resolve(_root, absoluto).FullPath.ShouldBe(absoluto);
    }

    [Fact]
    public void Resolve_CaminhoInexistenteDentroDoWorkspace_EPermitido()
    {
        // Existência é problema da ferramenta, não do jail. O jail responde
        // "este caminho está dentro?", e a ferramenta responde "ele existe?".
        var resolved = WorkspacePathJail.Resolve(_root, @"src\ainda-nao-existe.srw");

        resolved.RelativePath.ShouldBe(Path.Combine("src", "ainda-nao-existe.srw"));
    }

    // --- Escapes que DEVEM falhar ------------------------------------------

    [Theory]
    [InlineData(@"..\..\windows\system32")]
    [InlineData(@"..\fora\segredo.txt")]
    [InlineData("../../etc/passwd")]
    [InlineData(@"src\..\..\fora\segredo.txt")]
    public void Resolve_TravessiaParaFora_ERecusada(string pedido)
    {
        var ex = Should.Throw<PathJailViolationException>(
            () => WorkspacePathJail.Resolve(_root, pedido));

        ex.Reason.ShouldContain("travessia");
    }

    [Fact]
    public void Resolve_CaminhoAbsolutoFora_ERecusado()
    {
        var ex = Should.Throw<PathJailViolationException>(
            () => WorkspacePathJail.Resolve(_root, Path.Combine(_outside, "segredo.txt")));

        ex.Reason.ShouldContain("fora do workspace");
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\drivers\etc\hosts")]
    [InlineData(@"D:\qualquer\coisa")]
    public void Resolve_CaminhoAbsolutoDeOutraArvore_ERecusado(string pedido)
    {
        Should.Throw<PathJailViolationException>(() => WorkspacePathJail.Resolve(_root, pedido));
    }

    [Theory]
    [InlineData(@"\\servidor\share\arquivo.srw")]
    [InlineData("//servidor/share/arquivo.srw")]
    public void Resolve_CaminhoUnc_ERecusado(string pedido)
    {
        var ex = Should.Throw<PathJailViolationException>(
            () => WorkspacePathJail.Resolve(_root, pedido));

        ex.Reason.ShouldContain("UNC");
    }

    [Fact]
    public void Resolve_ByteNulo_ERecusado()
    {
        var ex = Should.Throw<PathJailViolationException>(
            () => WorkspacePathJail.Resolve(_root, "src\0\\..\\..\\fora"));

        ex.Reason.ShouldContain("byte nulo");
    }

    [Fact]
    public void Resolve_PrefixoParecidoComARaiz_ERecusado()
    {
        // 'workspace-outro' começa com 'workspace'. Sem o separador na comparação
        // de prefixo, este seria um escape trivial.
        var vizinho = _root + "-outro";
        Directory.CreateDirectory(vizinho);

        try
        {
            Should.Throw<PathJailViolationException>(
                () => WorkspacePathJail.Resolve(_root, Path.Combine(vizinho, "arquivo.txt")));
        }
        finally
        {
            Directory.Delete(vizinho, recursive: true);
        }
    }

    [Fact]
    public void Resolve_RaizNaoAbsoluta_ERecusada()
    {
        var ex = Should.Throw<PathJailViolationException>(
            () => WorkspacePathJail.Resolve(@"fontes\relativo", "arquivo.srw"));

        ex.Reason.ShouldContain("absoluto");
    }

    // --- Junction: o escape mais fácil de montar e mais difícil de notar ---

    [Fact]
    public void Resolve_JunctionApontandoParaFora_ERecusada()
    {
        var junction = Path.Combine(_root, "atalho");

        if (!TryCreateJunction(junction, _outside))
        {
            Assert.Skip(
                "Não foi possível criar uma junction nesta máquina (mklink /J falhou). " +
                "Este teste NÃO foi executado e NÃO está aprovado.");
        }

        var ex = Should.Throw<PathJailViolationException>(
            () => WorkspacePathJail.Resolve(_root, "atalho"));

        ex.Reason.ShouldContain("junction");
    }

    [Fact]
    public void Resolve_ArquivoAtravesDeJunctionNoMeioDoCaminho_ERecusado()
    {
        // Este é o caso que uma verificação só do alvo deixaria passar:
        // <raiz>\atalho\segredo.txt passa na contenção textual, porque
        // textualmente está dentro da raiz, e lê de fora da árvore.
        var junction = Path.Combine(_root, "atalho");

        if (!TryCreateJunction(junction, _outside))
        {
            Assert.Skip(
                "Não foi possível criar uma junction nesta máquina (mklink /J falhou). " +
                "Este teste NÃO foi executado e NÃO está aprovado.");
        }

        var ex = Should.Throw<PathJailViolationException>(
            () => WorkspacePathJail.Resolve(_root, @"atalho\segredo.txt"));

        ex.Reason.ShouldContain("junction");
    }

    [Fact]
    public void Resolve_JunctionApontandoParaDentro_TambemERecusada()
    {
        // Rigor deliberado: mesmo apontando para dentro, o alvo de um link pode
        // mudar depois do cadastro, e a plataforma não revalida a cada acesso.
        var junction = Path.Combine(_root, "atalho-interno");
        var alvo = Path.Combine(_root, "src");

        if (!TryCreateJunction(junction, alvo))
        {
            Assert.Skip("Não foi possível criar uma junction nesta máquina (mklink /J falhou).");
        }

        Should.Throw<PathJailViolationException>(
            () => WorkspacePathJail.Resolve(_root, "atalho-interno"));
    }

    private bool TryCreateJunction(string link, string target)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{link}\" \"{target}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });

            if (process is null)
            {
                return false;
            }

            process.WaitForExit(10_000);

            if (process.ExitCode != 0 || !Directory.Exists(link))
            {
                return false;
            }

            _junctions.Add(link);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException
                                      or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
