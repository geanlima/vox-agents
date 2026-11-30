using System.Collections.Frozen;
using VoxAgents.Application.Tools;
using VoxAgents.Domain.Agents;

namespace VoxAgents.Infrastructure.Tools;

/// <summary>
/// Catálogo de ferramentas.
///
/// Nome duplicado é erro de configuração e falha na construção, não na primeira
/// chamada: duas ferramentas com o mesmo nome resolveriam para uma das duas sem
/// dizer qual, e o modelo não teria como saber qual chamou.
/// </summary>
internal sealed class ToolRegistry : IToolRegistry
{
    private readonly FrozenDictionary<string, IAgentTool> _tools;

    public ToolRegistry(IEnumerable<IAgentTool> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);

        var materialized = tools.ToArray();

        var duplicates = materialized
            .GroupBy(t => t.Descriptor.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToArray();

        if (duplicates.Length > 0)
        {
            throw new InvalidOperationException(
                $"Ferramentas com nome duplicado: {string.Join(", ", duplicates)}. " +
                "O nome é o identificador que o modelo usa para chamar, e precisa ser único.");
        }

        _tools = materialized.ToFrozenDictionary(
            t => t.Descriptor.Name, StringComparer.OrdinalIgnoreCase);

        Descriptors = [.. materialized
            .Select(t => t.Descriptor)
            .OrderBy(d => d.Name, StringComparer.Ordinal)];
    }

    public IReadOnlyCollection<ToolDescriptor> Descriptors { get; }

    public bool TryGet(string name, out IAgentTool tool)
    {
        if (!string.IsNullOrWhiteSpace(name) && _tools.TryGetValue(name.Trim(), out var found))
        {
            tool = found;
            return true;
        }

        tool = null!;
        return false;
    }

    public IReadOnlyCollection<ToolDescriptor> DescriptorsFor(
        IReadOnlyCollection<AgentPermissionKind> grantedPermissions)
    {
        ArgumentNullException.ThrowIfNull(grantedPermissions);

        var granted = grantedPermissions.ToHashSet();

        // Oferecer ao modelo uma ferramenta que ele não pode usar gera tentativa,
        // recusa e custo, sem nenhum ganho.
        return [.. Descriptors.Where(d => granted.Contains(d.RequiredPermission))];
    }
}
