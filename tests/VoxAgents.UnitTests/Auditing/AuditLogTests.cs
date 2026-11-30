using VoxAgents.Domain.Auditing;

namespace VoxAgents.UnitTests.Auditing;

public sealed class AuditLogTests
{
    private static readonly DateTimeOffset Moment =
        new(2026, 11, 30, 14, 30, 0, TimeSpan.FromHours(-3));

    [Fact]
    public void Create_ConverteMomentoParaUtc()
    {
        var entry = AuditLog.Create(
            Moment, AuditCategory.Demand, "DemandCreated", AuditOutcome.Succeeded);

        entry.OccurredAt.Offset.ShouldBe(TimeSpan.Zero);
        entry.OccurredAt.ShouldBe(Moment.ToUniversalTime());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RejeitaActionVazia(string action)
    {
        Should.Throw<ArgumentException>(() => AuditLog.Create(
            Moment, AuditCategory.System, action, AuditOutcome.Succeeded));
    }

    [Fact]
    public void Create_RejeitaActionNula()
    {
        Should.Throw<ArgumentNullException>(() => AuditLog.Create(
            Moment, AuditCategory.System, null!, AuditOutcome.Succeeded));
    }

    [Fact]
    public void Create_RejeitaActionAcimaDoLimite()
    {
        var action = new string('a', AuditLog.ActionMaxLength + 1);

        Should.Throw<ArgumentException>(() => AuditLog.Create(
            Moment, AuditCategory.System, action, AuditOutcome.Succeeded));
    }

    [Fact]
    public void Create_TruncaDetalheLongoSemLancarExcecao()
    {
        var detail = new string('x', AuditLog.DetailMaxLength + 500);

        var entry = AuditLog.Create(
            Moment, AuditCategory.Tool, "ToolExecuted", AuditOutcome.Succeeded, detail: detail);

        entry.Detail!.Length.ShouldBe(AuditLog.DetailMaxLength);
        entry.DetailTruncated.ShouldBeTrue();
    }

    [Fact]
    public void Create_NaoMarcaTruncamentoQuandoDetalheCabe()
    {
        var entry = AuditLog.Create(
            Moment, AuditCategory.Tool, "ToolExecuted", AuditOutcome.Succeeded, detail: "ok");

        entry.Detail.ShouldBe("ok");
        entry.DetailTruncated.ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Create_NormalizaIdentificadoresVaziosParaNulo(string? value)
    {
        var entry = AuditLog.Create(
            Moment,
            AuditCategory.Security,
            "PermissionDenied",
            AuditOutcome.Denied,
            actorId: value,
            subjectType: value,
            subjectId: value,
            correlationId: value);

        entry.ActorId.ShouldBeNull();
        entry.SubjectType.ShouldBeNull();
        entry.SubjectId.ShouldBeNull();
        entry.CorrelationId.ShouldBeNull();
    }

    [Fact]
    public void Create_RecusaDeSegurancaEDesfechoDistintoDeFalha()
    {
        // Recusa por permissao nao deve ser confundida com erro de execucao:
        // sao sinais diferentes para quem audita.
        var denied = AuditLog.Create(
            Moment, AuditCategory.Security, "ToolExecutionDenied", AuditOutcome.Denied);

        denied.Outcome.ShouldBe(AuditOutcome.Denied);
        denied.Outcome.ShouldNotBe(AuditOutcome.Failed);
    }

    [Fact]
    public void Create_PreencheAtorPadraoComoSistema()
    {
        var entry = AuditLog.Create(
            Moment, AuditCategory.System, "ApplicationStarted", AuditOutcome.Succeeded);

        entry.ActorType.ShouldBe(AuditActorType.System);
        entry.ActorId.ShouldBeNull();
    }
}
