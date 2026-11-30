using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace VoxAgents.IntegrationTests.Api;

/// <summary>
/// Endpoint de diagnóstico de IA.
///
/// Existe para responder "o provedor está configurado?" sem abrir o arquivo de
/// segredos. O teste mais importante aqui é o que verifica que a resposta não
/// carrega nada que se pareça com uma credencial.
/// </summary>
public sealed class AiDiagnosticsEndpointTests
{
    [Fact]
    public async Task Diagnostico_ListaProvedoresRegistradosEVersaoDaTabelaDePrecos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new VoxAgentsApiFactory(TestDatabase.RequireConnectionString());
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            new Uri("/api/diagnostics/ai", UriKind.Relative), ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);

        body.GetProperty("pricingVersion").GetString().ShouldNotBeNullOrWhiteSpace();
        body.GetProperty("currency").GetString().ShouldBe("USD");

        var providers = body.GetProperty("providers").EnumerateArray().ToArray();
        providers.ShouldNotBeEmpty();

        // Anthropic é o provedor primário (ADR-018) e precisa estar registrado,
        // esteja ou não configurado.
        providers.ShouldContain(p => p.GetProperty("provider").GetString() == "Anthropic");

        foreach (var provider in providers)
        {
            provider.TryGetProperty("isConfigured", out var configured).ShouldBeTrue();
            configured.ValueKind.ShouldBeOneOf(JsonValueKind.True, JsonValueKind.False);
        }
    }

    [Fact]
    public async Task Diagnostico_NaoVazaNadaQueSePareceComCredencial()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new VoxAgentsApiFactory(TestDatabase.RequireConnectionString());
        using var client = factory.CreateClient();

        var body = await client.GetStringAsync(
            new Uri("/api/diagnostics/ai", UriKind.Relative), ct);

        // Prefixo de chave da Anthropic, nomes de campo de credencial e qualquer
        // menção a chave. O endpoint informa apenas um booleano.
        body.ShouldNotContain("sk-ant", Case.Insensitive);
        body.ShouldNotContain("apiKey", Case.Insensitive);
        body.ShouldNotContain("authToken", Case.Insensitive);
        body.ShouldNotContain("secret", Case.Insensitive);
    }
}
