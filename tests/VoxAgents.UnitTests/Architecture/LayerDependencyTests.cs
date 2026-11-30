using System.Reflection;

namespace VoxAgents.UnitTests.Architecture;

/// <summary>
/// Testes de arquitetura: as fronteiras de camada sao verificadas pelo build,
/// nao pela disciplina de quem escreve o codigo.
///
/// Sustentam o ADR-004 (abstracao propria de IA) e o ADR-005 (orquestracao propria).
/// Se um destes testes falhar, uma dependencia atravessou uma fronteira de camada.
/// </summary>
public sealed class LayerDependencyTests
{
    private static readonly string[] InfrastructureOnlyAssemblies =
    [
        "Microsoft.EntityFrameworkCore",
        "Npgsql",

        // SDKs de provedores de IA. "Anthropic" entrou na Fase D: o adaptador
        // vive em Infrastructure, e nenhum tipo dele pode aparecer em assinatura
        // de Application (ADR-004 / ADR-018).
        "Anthropic",
        "OpenAI",
        "Azure.AI",
        "OllamaSharp",
        "Mscc.GenerativeAI",

        // Microsoft.Extensions.AI e a abstracao de chat da Microsoft. Application
        // usa a porta propria IAiProvider, nao esta. O prefixo e exato de
        // proposito: Application depende legitimamente de outros
        // Microsoft.Extensions.*, como DependencyInjection.Abstractions.
        "Microsoft.Extensions.AI",

        "Microsoft.Agents",
        "Microsoft.AspNetCore",
        "Serilog"
    ];

    [Fact]
    public void Domain_NaoDependeDeNenhumaOutraCamada()
    {
        var referencias = ReferencedAssemblyNames(typeof(Domain.Auditing.AuditLog).Assembly);

        referencias.ShouldNotContain(name => name.StartsWith("VoxAgents.", StringComparison.Ordinal),
            "A camada de dominio nao deve depender de nenhum outro projeto da solucao.");
    }

    [Fact]
    public void Domain_NaoDependeDeFrameworksDeInfraestrutura()
    {
        var referencias = ReferencedAssemblyNames(typeof(Domain.Auditing.AuditLog).Assembly);

        foreach (var proibido in InfrastructureOnlyAssemblies)
        {
            referencias.ShouldNotContain(
                name => name.StartsWith(proibido, StringComparison.Ordinal),
                $"A camada de dominio nao deve referenciar {proibido}.");
        }
    }

    [Fact]
    public void Application_NaoDependeDeOrmNemDeProvedorDeIa()
    {
        var referencias = ReferencedAssemblyNames(typeof(Application.DependencyInjection).Assembly);

        foreach (var proibido in InfrastructureOnlyAssemblies)
        {
            referencias.ShouldNotContain(
                name => name.StartsWith(proibido, StringComparison.Ordinal),
                $"""
                A camada de aplicacao nao deve referenciar {proibido}.
                O acesso ocorre por portas definidas em Application.Abstractions,
                implementadas em Infrastructure (ADR-004).
                """);
        }
    }

    [Fact]
    public void Application_DependeApenasDoDominio()
    {
        var referencias = ReferencedAssemblyNames(typeof(Application.DependencyInjection).Assembly)
            .Where(name => name.StartsWith("VoxAgents.", StringComparison.Ordinal))
            .ToArray();

        referencias.ShouldBe(["VoxAgents.Domain"]);
    }

    [Fact]
    public void AgentEngine_NaoDependeDeApiNemDeFrontend()
    {
        // O motor de agentes deve ser independente da interface grafica.
        var assembly = Assembly.Load("VoxAgents.AgentEngine");
        var referencias = ReferencedAssemblyNames(assembly);

        referencias.ShouldNotContain(name => name.StartsWith("VoxAgents.Api", StringComparison.Ordinal));
        referencias.ShouldNotContain(name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    private static string[] ReferencedAssemblyNames(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty)];
}
