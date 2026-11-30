namespace VoxAgents.Application.Abstractions;

/// <summary>
/// Verificação de existência de diretório.
///
/// Existe como porta porque o domínio não faz I/O: <c>ProjectWorkspace</c> valida
/// o <b>formato</b> do caminho (absoluto, sem travessia, sem UNC) e esta porta
/// responde se o diretório existe de fato. As duas verificações juntas atendem ao
/// critério de aceite da Fase C: caminho relativo ou inexistente é rejeitado no
/// cadastro.
///
/// Também isola o teste: um caso de uso pode ser testado com uma sonda falsa, sem
/// criar diretórios na máquina de quem roda a suíte.
/// </summary>
public interface IDirectoryProbe
{
    /// <summary>True se o caminho existe e é um diretório.</summary>
    bool DirectoryExists(string absolutePath);

    /// <summary>
    /// True se o caminho é um link simbólico, junction ou outro ponto de nova
    /// análise. Um workspace não pode ter raiz em link: o alvo pode mudar depois
    /// do cadastro e levar o path jail para fora (docs/SECURITY.md).
    /// </summary>
    bool IsReparsePoint(string absolutePath);
}
