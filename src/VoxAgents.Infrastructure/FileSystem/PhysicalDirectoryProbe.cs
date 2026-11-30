using VoxAgents.Application.Abstractions;

namespace VoxAgents.Infrastructure.FileSystem;

/// <summary>
/// Sonda de diretório sobre o sistema de arquivos real.
///
/// Deliberadamente minúscula e sem estado: é o único ponto da plataforma que
/// toca o disco durante o cadastro de um workspace, e quanto menor, menor a
/// superfície a revisar.
///
/// Erros de acesso são tratados como "não existe" em vez de propagados: um
/// diretório que a plataforma não consegue inspecionar não serve como raiz de
/// path jail, e a distinção entre "não existe" e "existe mas é inacessível" não
/// muda a decisão.
/// </summary>
internal sealed class PhysicalDirectoryProbe : IDirectoryProbe
{
    public bool DirectoryExists(string absolutePath)
    {
        if (string.IsNullOrWhiteSpace(absolutePath))
        {
            return false;
        }

        try
        {
            return Directory.Exists(absolutePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public bool IsReparsePoint(string absolutePath)
    {
        if (string.IsNullOrWhiteSpace(absolutePath))
        {
            return false;
        }

        try
        {
            var info = new DirectoryInfo(absolutePath);

            if (!info.Exists)
            {
                return false;
            }

            // LinkTarget cobre link simbólico e junction no Windows; o atributo
            // ReparsePoint é verificado também porque há pontos de nova análise
            // que não expõem LinkTarget.
            return info.LinkTarget is not null
                   || info.Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or ArgumentException or NotSupportedException)
        {
            // Na dúvida, recusa. Um caminho que não se consegue inspecionar não
            // pode ser aceito como raiz de workspace.
            return true;
        }
    }
}
