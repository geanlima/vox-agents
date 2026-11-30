namespace VoxAgents.Domain.Agents;

/// <summary>
/// Situação operacional de um agente. Os 15 valores vêm da especificação.
///
/// Deve refletir atividade real. Nunca simular ocupação, tempo de trabalho ou
/// produtividade (especificação, item 6).
/// </summary>
public enum AgentOperationalStatus
{
    Offline,
    Available,
    Assigned,
    Analyzing,
    Planning,
    AwaitingApproval,
    Working,
    Building,
    Testing,
    Reviewing,
    WaitingForDependency,
    Blocked,
    Paused,
    Error,
    Disabled
}

public enum AgentSeniority
{
    Junior,
    Mid,
    Senior,
    Specialist,
    Lead,
    Principal
}

/// <summary>
/// Provedor de inteligência artificial. Cada agente pode usar um diferente
/// (especificação, item 4).
/// </summary>
public enum AiProviderKind
{
    /// <summary>Anthropic Claude. Provedor primário (ADR-004 revisada).</summary>
    Anthropic,
    OpenAI,
    AzureOpenAI,
    GoogleGemini,
    Ollama,
    LocalModel
}

/// <summary>
/// Permissões concedidas a um agente.
///
/// Enum, não texto livre: permissão escrita como string aceita erro de digitação,
/// e permissão com erro de digitação é permissão negada por acidente — ou, pior,
/// concedida por acidente. A verificação acontece no backend, independentemente
/// das instruções do agente (especificação, item 18, regra 15).
/// </summary>
public enum AgentPermissionKind
{
    FileSystemList,
    FileSystemSearch,
    FileSystemRead,
    FileSystemWrite,
    GitRead,
    GitCommitLocal,
    GitPush,
    SvnRead,
    SvnCommit,
    PowerBuilderAnalyze,
    PowerBuilderExport,
    PowerBuilderImport,
    PowerBuilderBuild,
    DatabaseMetadataRead,
    DatabaseQueryRead,
    ProcessExecute,
    TestExecute
}

/// <summary>
/// Classificação de leitura e escrita das permissões.
///
/// Existe para que "nenhuma ferramenta de escrita registrada" (ADR-014) seja uma
/// afirmação verificável por código, e não uma promessa em documento.
/// </summary>
public static class AgentPermissions
{
    private static readonly AgentPermissionKind[] WriteOperations =
    [
        AgentPermissionKind.FileSystemWrite,
        AgentPermissionKind.GitCommitLocal,
        AgentPermissionKind.GitPush,
        AgentPermissionKind.SvnCommit,
        AgentPermissionKind.PowerBuilderImport,
        AgentPermissionKind.PowerBuilderBuild,
        AgentPermissionKind.ProcessExecute
    ];

    /// <summary>
    /// Permissões que alteram o estado de algo fora da plataforma.
    ///
    /// <see cref="AgentPermissionKind.PowerBuilderBuild"/> conta como escrita porque
    /// a compilação grava artefatos e pode regenerar bibliotecas.
    /// <see cref="AgentPermissionKind.PowerBuilderExport"/> não conta: lê do PBL e
    /// grava apenas no workspace de trabalho da plataforma.
    /// </summary>
    public static IReadOnlyCollection<AgentPermissionKind> Write => WriteOperations;

    public static bool IsWriteOperation(AgentPermissionKind kind) =>
        Array.IndexOf(WriteOperations, kind) >= 0;

    public static bool IsReadOperation(AgentPermissionKind kind) => !IsWriteOperation(kind);
}
