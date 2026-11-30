using System.Collections.Frozen;
using VoxAgents.Application.Ai;
using VoxAgents.Domain.Agents;

namespace VoxAgents.Infrastructure.Ai;

/// <summary>
/// Registro de provedores, resolvido por <see cref="AiProviderKind"/>.
///
/// Dois provedores do mesmo tipo é erro de configuração e falha na construção,
/// não na primeira chamada: um registro ambíguo resolveria para um dos dois sem
/// dizer qual.
/// </summary>
internal sealed class AiProviderRegistry : IAiProviderRegistry
{
    private readonly FrozenDictionary<AiProviderKind, IAiProvider> _providers;

    public AiProviderRegistry(IEnumerable<IAiProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        var duplicates = providers
            .GroupBy(p => p.Kind)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToArray();

        if (duplicates.Length > 0)
        {
            throw new InvalidOperationException(
                $"Mais de um provedor registrado para: {string.Join(", ", duplicates)}. " +
                "Cada tipo de provedor aceita uma única implementação.");
        }

        _providers = providers.ToFrozenDictionary(p => p.Kind);
    }

    public IReadOnlyCollection<AiProviderKind> RegisteredKinds => _providers.Keys;

    public bool TryResolve(AiProviderKind kind, out IAiProvider provider)
    {
        if (_providers.TryGetValue(kind, out var found) && found.IsConfigured)
        {
            provider = found;
            return true;
        }

        provider = null!;
        return false;
    }

    public IAiProvider Resolve(AiProviderKind kind)
    {
        if (!_providers.TryGetValue(kind, out var provider))
        {
            throw new AiProviderUnavailableException(
                kind,
                $"Nenhum adaptador registrado para este provedor. " +
                $"Registrados: {string.Join(", ", _providers.Keys)}.");
        }

        if (!provider.IsConfigured)
        {
            throw new AiProviderUnavailableException(
                kind, "O adaptador está registrado mas não está configurado (falta credencial).");
        }

        return provider;
    }
}
