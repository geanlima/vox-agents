using System.Collections.Frozen;
using System.Text;

namespace VoxAgents.Tools.FileSystem;

/// <summary>Motivo pelo qual um arquivo não pode ser lido como texto.</summary>
public enum FileRejectionReason
{
    None,
    NotFound,

    /// <summary>Binário conhecido, como PBL. Exige ferramenta oficial.</summary>
    OpaqueBinary,

    /// <summary>Conteúdo binário detectado por inspeção, sem extensão conhecida.</summary>
    BinaryContent,

    TooLarge
}

/// <summary>Resultado da inspeção de um arquivo.</summary>
public sealed record FileInspection(
    FileRejectionReason Rejection,
    string? Message,
    long SizeBytes,
    Encoding? DetectedEncoding,
    string? EncodingName)
{
    public bool IsReadableText => Rejection == FileRejectionReason.None;
}

/// <summary>
/// Portão de leitura de arquivos.
///
/// Duas responsabilidades, e as duas vêm de decisões registradas:
///
/// <b>Recusar binário (ADR-007).</b> Ler um PBL como texto produz lixo, e lixo no
/// contexto do modelo produz alucinação confiante — o pior resultado possível em
/// análise de impacto. A recusa é por extensão <b>e</b> por assinatura, porque
/// renomear um arquivo é trivial.
///
/// <b>Preservar encoding.</b> Fontes PowerBuilder exportados aparecem em UTF-16LE
/// com BOM, UTF-8 com e sem BOM, e em páginas de código ANSI. O encoding detectado
/// é devolvido junto com o conteúdo para que uma eventual reescrita (Sprint 02)
/// possa gravar no mesmo formato. Reescrever um fonte UTF-16 como UTF-8 corromperia
/// o arquivo de um jeito que o PowerBuilder só reclama na importação.
/// </summary>
public static class SourceFileGate
{
    /// <summary>Teto de leitura. Acima disso, a ferramenta exige faixa de linhas.</summary>
    public const long MaxReadableBytes = 8 * 1024 * 1024;

    /// <summary>
    /// Extensões de binário do PowerBuilder, recusadas sempre.
    ///
    /// <c>.pbg</c> e <c>.pbr</c> são texto, mas são listas de build, não fonte:
    /// ficam fora desta lista e são lidas normalmente.
    /// </summary>
    public static readonly FrozenSet<string> OpaqueExtensions =
        new[] { ".pbl", ".pbd", ".exe", ".dll", ".pdb", ".zip", ".pbx" }
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Assinaturas de binário verificadas no conteúdo.
    ///
    /// <c>HDR*</c> é a assinatura real de um PBL do PowerBuilder 22, confirmada
    /// nos arquivos do Tutorial: <c>48 44 52 2A</c>, seguida de "PowerBuilder" em
    /// UTF-16LE.
    /// </summary>
    private static readonly (byte[] Magic, string Description)[] BinarySignatures =
    [
        ([0x48, 0x44, 0x52, 0x2A], "biblioteca do PowerBuilder (assinatura HDR*)"),
        ([0x4D, 0x5A], "executável ou DLL do Windows (assinatura MZ)"),
        ([0x50, 0x4B, 0x03, 0x04], "arquivo compactado (assinatura PK)")
    ];

    /// <summary>Inspeciona o arquivo sem carregar o conteúdo inteiro.</summary>
    public static FileInspection Inspect(string fullPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullPath);

        FileInfo info;

        try
        {
            info = new FileInfo(fullPath);

            if (!info.Exists)
            {
                return new FileInspection(
                    FileRejectionReason.NotFound, "O arquivo não existe.", 0, null, null);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or ArgumentException or NotSupportedException)
        {
            return new FileInspection(
                FileRejectionReason.NotFound,
                $"O arquivo não pôde ser inspecionado ({ex.GetType().Name}).", 0, null, null);
        }

        var extension = Path.GetExtension(fullPath);

        if (OpaqueExtensions.Contains(extension))
        {
            return new FileInspection(
                FileRejectionReason.OpaqueBinary,
                $"'{extension}' é um formato binário e não pode ser lido como texto. " +
                "Objetos dentro de uma biblioteca do PowerBuilder exigem exportação por " +
                "ferramenta oficial compatível com a versão instalada (ORCAScript).",
                info.Length, null, null);
        }

        byte[] header;

        try
        {
            using var stream = info.OpenRead();
            header = new byte[Math.Min(4096, info.Length)];
            var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            header = header[..read];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new FileInspection(
                FileRejectionReason.NotFound,
                $"O arquivo não pôde ser aberto ({ex.GetType().Name}).", info.Length, null, null);
        }

        // Assinatura antes do tamanho: um PBL renomeado para .srw precisa ser
        // recusado pelo motivo certo, não por ser grande.
        foreach (var (magic, description) in BinarySignatures)
        {
            if (StartsWith(header, magic))
            {
                return new FileInspection(
                    FileRejectionReason.OpaqueBinary,
                    $"O conteúdo é de {description}, independentemente da extensão '{extension}'. " +
                    "Binário não é lido como texto.",
                    info.Length, null, null);
            }
        }

        var (encoding, encodingName, bomLength) = DetectEncoding(header);

        if (LooksBinary(header, bomLength, encoding))
        {
            return new FileInspection(
                FileRejectionReason.BinaryContent,
                "O conteúdo parece binário (bytes de controle fora do esperado para texto).",
                info.Length, null, null);
        }

        if (info.Length > MaxReadableBytes)
        {
            return new FileInspection(
                FileRejectionReason.TooLarge,
                $"O arquivo tem {info.Length} bytes, acima do limite de {MaxReadableBytes}. " +
                "Use faixa de linhas (startLine e lineCount) para ler um trecho.",
                info.Length, encoding, encodingName);
        }

        return new FileInspection(FileRejectionReason.None, null, info.Length, encoding, encodingName);
    }

    /// <summary>
    /// Detecta o encoding pelo BOM; na ausência dele, decide entre UTF-8 e
    /// UTF-16LE sem BOM.
    ///
    /// UTF-16LE sem BOM é detectado pela abundância de bytes nulos em posições
    /// ímpares, que é o padrão de texto ASCII codificado em dois bytes. Sem essa
    /// heurística, um fonte exportado assim seria lido como texto intercalado com
    /// nulos e classificado como binário.
    /// </summary>
    private static (Encoding Encoding, string Name, int BomLength) DetectEncoding(byte[] header)
    {
        if (header.Length >= 3 && header[0] == 0xEF && header[1] == 0xBB && header[2] == 0xBF)
        {
            return (new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), "utf-8-bom", 3);
        }

        if (header.Length >= 2 && header[0] == 0xFF && header[1] == 0xFE)
        {
            return (new UnicodeEncoding(bigEndian: false, byteOrderMark: true), "utf-16le-bom", 2);
        }

        if (header.Length >= 2 && header[0] == 0xFE && header[1] == 0xFF)
        {
            return (new UnicodeEncoding(bigEndian: true, byteOrderMark: true), "utf-16be-bom", 2);
        }

        if (LooksLikeUtf16WithoutBom(header))
        {
            return (new UnicodeEncoding(bigEndian: false, byteOrderMark: false), "utf-16le", 0);
        }

        // UTF-8 sem BOM é o padrão. Decodificação permissiva de propósito: um
        // fonte legado em ANSI com um acento isolado deve ser legível, não recusado.
        return (new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), "utf-8", 0);
    }

    private static bool LooksLikeUtf16WithoutBom(byte[] header)
    {
        if (header.Length < 16)
        {
            return false;
        }

        var sample = Math.Min(header.Length - (header.Length % 2), 512);
        var nullsAtOdd = 0;

        for (var i = 1; i < sample; i += 2)
        {
            if (header[i] == 0)
            {
                nullsAtOdd++;
            }
        }

        return nullsAtOdd > sample / 4;
    }

    private static bool LooksBinary(byte[] header, int bomLength, Encoding encoding)
    {
        var isUtf16 = encoding.CodePage is 1200 or 1201;
        var control = 0;
        var considered = 0;

        for (var i = bomLength; i < header.Length; i++)
        {
            var b = header[i];

            // Em UTF-16, byte nulo é metade de um caractere ASCII, não ruído.
            if (isUtf16 && b == 0)
            {
                continue;
            }

            considered++;

            if (b is 0 || (b < 0x09) || (b is > 0x0D and < 0x20 and not 0x1B))
            {
                control++;
            }
        }

        return considered > 0 && control * 100 / considered > 2;
    }

    private static bool StartsWith(byte[] buffer, byte[] prefix)
    {
        if (buffer.Length < prefix.Length)
        {
            return false;
        }

        for (var i = 0; i < prefix.Length; i++)
        {
            if (buffer[i] != prefix[i])
            {
                return false;
            }
        }

        return true;
    }
}
