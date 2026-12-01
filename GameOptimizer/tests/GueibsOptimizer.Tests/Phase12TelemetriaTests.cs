using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests;

/// <summary>
/// Fase 12: telemetria por tarefas agendadas. Tudo roda no Agendador falso (FakeTaskScheduler): nenhuma tarefa real
/// da máquina é lida ou alterada durante o dotnet test.
/// </summary>
public sealed class Phase12TelemetriaTests
{
    private const string Ceip = @"\Microsoft\Windows\Customer Experience Improvement Program";
    private const string AppExp = @"\Microsoft\Windows\Application Experience";
    private const string Diag = @"\Microsoft\Windows\Diagnosis";

    private static readonly TelemetryTaskDefinition A = new(Ceip, "Consolidator", "a");
    private static readonly TelemetryTaskDefinition B = new(AppExp, "StartupAppTask", "b");
    private static readonly TelemetryTaskDefinition C = new(Diag, "UnexpectedCodePath", "c");

    private static string Json(string tasks, string extra = "") =>
        $$"""{ "version": 1, "notes": "x"{{extra}}, "tasks": [ {{tasks}} ] }""";

    private static string TaskJson(string folder, string name, string description = "d") =>
        $$"""{ "folder": "{{folder.Replace("\\", "\\\\")}}", "name": "{{name}}", "description": "{{description}}" }""";

    // ---------------- lista e schema ----------------

    [Fact]
    public void ListaEmbutidaCarregaSoAsTresPastasSemDuplicados()
    {
        var list = TelemetryTasksLoader.Default;
        Assert.NotEmpty(list);
        Assert.All(list, t => Assert.Contains(t.Folder, TelemetryTasksLoader.AllowedFolders));
        Assert.Equal(list.Count, list.Select(t => t.FullPath.ToLowerInvariant()).Distinct().Count());
        Assert.All(list, t => Assert.False(string.IsNullOrWhiteSpace(t.Description)));
        foreach (var name in new[] { "Consolidator", "UsbCeip", "Microsoft Compatibility Appraiser", "StartupAppTask", "RecommendedTroubleshootingScanner", "Scheduled" })
            Assert.Contains(list, t => t.Name == name);
    }

    [Theory]
    [InlineData("WindowsUpdate")]
    [InlineData("Windows Defender")]
    [InlineData("BitLocker")]
    [InlineData("Backup")]
    [InlineData("Power Efficiency Diagnostics")]
    [InlineData("Time Synchronization")]
    [InlineData("UpdateOrchestrator")]
    public void AllowlistNuncaAceitaPastasProibidas(string folder)
    {
        string path = @"\Microsoft\Windows\" + folder;
        Assert.DoesNotContain(TelemetryTasksLoader.AllowedFolders, f => f.Equals(path, StringComparison.OrdinalIgnoreCase));
        var ex = Assert.Throws<TelemetryTasksValidationException>(() => TelemetryTasksLoader.Parse(Json(TaskJson(path, "Qualquer"))));
        Assert.Contains(ex.Errors, e => e.Contains("allowlist"));
        Assert.DoesNotContain(TelemetryTasksLoader.Default, t => t.Folder.Contains(folder, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ParserLeUmArquivoValido()
    {
        var list = TelemetryTasksLoader.Parse(Json(TaskJson(Ceip, "Consolidator") + "," + TaskJson(Diag, "Scheduled", "diagnóstico")));
        Assert.Equal(2, list.Count);
        Assert.Equal($@"{Diag}\Scheduled", list[1].FullPath);
        Assert.Equal("diagnóstico", list[1].Description);
    }

    [Theory]
    [InlineData("duplicado")]
    [InlineData("sem-descricao")]
    [InlineData("nome-invalido")]
    [InlineData("campo-extra")]
    [InlineData("versao")]
    [InlineData("vazio")]
    [InlineData("terceiros")]
    public void SchemaFechadoRecusaOArquivo(string caso)
    {
        string json = caso switch
        {
            "duplicado" => Json(TaskJson(Ceip, "Consolidator") + "," + TaskJson(Ceip, "consolidator")),
            "sem-descricao" => Json(TaskJson(Ceip, "Consolidator", " ")),
            "nome-invalido" => Json(TaskJson(Ceip, @"..\..\WindowsUpdate\Scheduled Start")),
            "campo-extra" => Json(TaskJson(Ceip, "Consolidator"), ", \"delete\": true"),
            "versao" => Json(TaskJson(Ceip, "Consolidator")).Replace("\"version\": 1", "\"version\": 2"),
            "vazio" => Json(""),
            _ => Json(TaskJson(@"\Google\Update", "GoogleUpdateTaskMachineCore"))
        };
        Assert.ThrowsAny<Exception>(() => TelemetryTasksLoader.Parse(json));
    }

    [Fact]
    public void CampoDesconhecidoNaTarefaRecusaOArquivo()
    {
        string json = Json($$"""{ "folder": "{{Ceip.Replace("\\", "\\\\")}}", "name": "UsbCeip", "description": "d", "action": "delete" }""");
        Assert.Throws<TelemetryTasksValidationException>(() => TelemetryTasksLoader.Parse(json));
    }

    // ---------------- estado do interruptor ----------------

    [Fact]
    public void InterruptorLigadaParcialDesabilitada()
    {
        Assert.Equal(TelemetryToggleState.On, TelemetryToggle.Compute([new(true, 0), new(true, 0), new(true, 0)]));
        Assert.Equal(TelemetryToggleState.Off, TelemetryToggle.Compute([new(true, 1), new(true, 1), new(true, 1)]));
        Assert.Equal(TelemetryToggleState.Partial, TelemetryToggle.Compute([new(true, 1), new(true, 0), new(true, 1)]));
        // Tarefas contam uma a uma: 2 de 3 desativadas deixa o interruptor Parcial.
        Assert.Equal(TelemetryToggleState.Partial, TelemetryToggle.Compute([new(true, 1), new(true, 1), new(true, 2.0 / 3)]));
        // Parte que não existe neste Windows não conta.
        Assert.Equal(TelemetryToggleState.Off, TelemetryToggle.Compute([new(true, 1), new(false, 0), new(true, 1)]));
        Assert.Equal(TelemetryToggleState.NotApplicable, TelemetryToggle.Compute([new(false, 0), new(false, 0)]));
        Assert.Equal("Ligada", TelemetryToggle.Text(TelemetryToggleState.On));
        Assert.Equal("Parcial", TelemetryToggle.Text(TelemetryToggleState.Partial));
        Assert.Equal("Desabilitada", TelemetryToggle.Text(TelemetryToggleState.Off));
    }

    [Fact]
    public void InterruptorAgrupaOsTresAjustesDoRegistro()
    {
        using var sys = new FakeSystem();
        var service = new TelemetryToggleService(sys.Tweaks, new FakeRestorePoints(true), sys.Context.Logger, dryRun: false);
        Assert.Equal(["privacy.telemetry-policy", "privacy.telemetry-services", "privacy.compat-tasks"], service.Tweaks.Select(t => t.Id));
        Assert.Equal(TelemetryToggleState.On, service.Read().State);
    }

    [Fact]
    public async Task InterruptorAplicaComPontoDeRestauracaoEDesfazTudo()
    {
        using var sys = new FakeSystem();
        string before = sys.Snapshot();
        var rp = new FakeRestorePoints(true);
        var service = new TelemetryToggleService(sys.Tweaks, rp, sys.Context.Logger, dryRun: false);

        var errors = await service.DisableAsync(_ => System.Threading.Tasks.Task.FromResult(false));
        Assert.NotNull(errors);
        Assert.Empty(errors!);
        Assert.Equal(1, rp.Calls);
        Assert.Equal(TelemetryToggleState.Off, service.Read().State);

        Assert.Empty(await service.EnableAsync());
        Assert.Equal(TelemetryToggleState.On, service.Read().State);
        Assert.Equal(before, sys.Snapshot());
    }

    [Fact]
    public async Task SemPontoDeRestauracaoEUsuarioCancelaNadaMuda()
    {
        using var sys = new FakeSystem();
        string before = sys.Snapshot();
        var service = new TelemetryToggleService(sys.Tweaks, new FakeRestorePoints(false), sys.Context.Logger, dryRun: false);
        Assert.Null(await service.DisableAsync(_ => System.Threading.Tasks.Task.FromResult(false)));
        Assert.Equal(before, sys.Snapshot());
    }

    // ---------------- ajuste de tarefas ----------------

    [Fact]
    public void AjusteDeclaraCategoriaRiscoNivelEBoost()
    {
        using var sys = new FakeSystem();
        var t = sys.Tweaks.All.OfType<TelemetryTasksTweak>().Single();
        Assert.Equal("privacy.compat-tasks", t.Id); // Id mantido: backups e perfis antigos continuam valendo
        Assert.Equal("Telemetria: tarefas agendadas", t.Name);
        Assert.Equal(TweakCategory.Privacy, t.Category);
        Assert.Equal(TweakRisk.Low, t.Risk);
        Assert.Equal(PerformanceLevel.Medio, t.Level);
        Assert.True(TweakText.IsRecommended(t));
        Assert.True(PerformanceLevels.Includes(PerformanceLevel.Medio, t));
        Assert.False(PerformanceLevels.Includes(PerformanceLevel.Baixo, t));
    }

    private static (FakeSystem Sys, TelemetryTasksTweak Tweak) Setup(bool dryRun = false)
    {
        var sys = new FakeSystem(dryRun);
        sys.Tasks.Seed(A.Folder, A.Name, true);
        sys.Tasks.Seed(B.Folder, B.Name, false); // já estava desabilitada antes do app
        sys.Tasks.Missing.Add(C.FullPath);       // não existe neste Windows
        return (sys, new TelemetryTasksTweak(sys.Context, [A, B, C]));
    }

    [Fact]
    public async Task DesfazerPreservaOEstadoOriginalDeCadaTarefa()
    {
        var (sys, tweak) = Setup();
        using var _ = sys;
        Assert.False(tweak.IsApplied());

        await tweak.ApplyAsync();
        Assert.True(tweak.IsApplied());
        Assert.False(sys.Tasks.IsEnabled(A.Folder, A.Name));
        var states = tweak.ReadStates();
        Assert.Equal(true, states.Single(s => s.Task == A).OriginalEnabled);
        Assert.Equal(false, states.Single(s => s.Task == B).OriginalEnabled);
        Assert.False(states.Single(s => s.Task == C).Exists);

        await tweak.RevertAsync();
        Assert.True(sys.Tasks.IsEnabled(A.Folder, A.Name));
        Assert.False(sys.Tasks.IsEnabled(B.Folder, B.Name)); // continua desabilitada ao reverter
        Assert.Empty(sys.Context.Backup.ForTweak(tweak.Id));
        Assert.DoesNotContain(sys.Tasks.Changes, c => c.Contains("StartupAppTask = habilitada"));
    }

    [Fact]
    public async Task DesfazerSemBackupNaoInventaEstado()
    {
        var (sys, tweak) = Setup();
        using var _ = sys;
        sys.Tasks.Seed(A.Folder, A.Name, false);
        await tweak.RevertAsync();
        Assert.Empty(sys.Tasks.Changes);
    }

    [Fact]
    public void TarefaInexistenteENaoAplicavelNuncaErro()
    {
        using var sys = new FakeSystem();
        sys.Tasks.Missing.Add(C.FullPath);
        var tweak = new TelemetryTasksTweak(sys.Context, [C]);
        Assert.False(tweak.IsApplicable());
        var ex = Record.Exception(() => tweak.ApplyAsync().GetAwaiter().GetResult());
        Assert.Null(ex);
        Assert.Empty(sys.Tasks.Changes);
    }

    [Fact]
    public async Task TarefaProtegidaFicaComoEstavaERegistraNoLog()
    {
        var (sys, tweak) = Setup();
        using var _ = sys;
        sys.Tasks.Protected.Add(A.FullPath);
        var log = new List<LogEntry>();
        sys.Context.Logger.EntryLogged += log.Add;

        await tweak.ApplyAsync(); // não lança
        Assert.True(sys.Tasks.IsEnabled(A.Folder, A.Name));
        Assert.Contains(log, e => e.Level == LogLevel.Warning && e.Message.Contains("protegida pelo Windows"));
        Assert.True(tweak.ReadStates().Single(s => s.Task == A).Protected);
        Assert.Null(tweak.ReadStates().Single(s => s.Task == A).OriginalEnabled); // nada guardado do que não mudou
        Assert.False(tweak.IsApplied());
        Assert.False(tweak.WasAppliedByApp); // protegida não vira "Desviado"
    }

    [Fact]
    public async Task WindowsReativouUmaTarefaMostraDesviadoEReaplicarMantemOOriginal()
    {
        var (sys, tweak) = Setup();
        using var _ = sys;
        await tweak.ApplyAsync();
        sys.Tasks.Seed(A.Folder, A.Name, true); // uma atualização grande religou a tarefa

        Assert.False(tweak.IsApplied());
        Assert.True(tweak.WasAppliedByApp);
        Assert.True(ScoreService.IsDrifted(tweak, applicable: true, applied: false));

        await tweak.ApplyAsync(); // Reaplicar
        Assert.True(tweak.IsApplied());
        Assert.Equal(true, tweak.ReadStates().Single(s => s.Task == A).OriginalEnabled);
        Assert.Equal(false, tweak.ReadStates().Single(s => s.Task == B).OriginalEnabled);
    }

    [Fact]
    public async Task ReativarUmaTarefaEsqueceSoElaESemDesviado()
    {
        var (sys, tweak) = Setup();
        using var _ = sys;
        sys.Tasks.Seed(B.Folder, B.Name, true);
        await tweak.ApplyAsync();
        Assert.Equal(TaskWriteResult.Ok, tweak.Reenable(A));
        Assert.True(sys.Tasks.IsEnabled(A.Folder, A.Name));
        Assert.Null(tweak.ReadStates().Single(s => s.Task == A).OriginalEnabled);
        Assert.NotNull(tweak.ReadStates().Single(s => s.Task == B).OriginalEnabled);
        Assert.False(tweak.WasAppliedByApp); // foi a pessoa que reativou: não é desvio
    }

    [Fact]
    public async Task DryRunListaCadaTarefaComOEstadoENaoMuda()
    {
        var (sys, tweak) = Setup(dryRun: true);
        using var _ = sys;
        var log = new List<LogEntry>();
        sys.Context.Logger.EntryLogged += log.Add;

        await tweak.ApplyAsync();
        Assert.Empty(sys.Tasks.Changes);
        Assert.Empty(sys.Context.Backup.ForTweak(tweak.Id));
        Assert.Contains(log, e => e.Level == LogLevel.Simulation && e.Message.Contains("Consolidator (atual: habilitada) seria desativada"));
        Assert.Contains(log, e => e.Level == LogLevel.Simulation && e.Message.Contains("StartupAppTask (atual: desabilitada)"));
        Assert.Contains(log, e => e.Message.Contains("UnexpectedCodePath") && e.Message.Contains("não aplicável"));
    }

    [Fact]
    public void ContagemDoPainelSoContaAsQueExistem()
    {
        var (sys, tweak) = Setup();
        using var _ = sys;
        Assert.Equal((1, 2), TelemetryToggle.CountTasks(tweak.ReadStates()));
    }

    [Fact]
    public async Task TarefaQueSumiuDuranteAplicarNaoDeixaBackup()
    {
        using var sys = new FakeSystem();
        var tweak = new TelemetryTasksTweak(sys.Context, [A]);
        Assert.True(tweak.IsApplicable());
        sys.Tasks.Protected.Clear();
        // Simula a tarefa sumir entre a leitura e a escrita: o backend devolve NotFound.
        var flaky = new FlakyScheduler(sys.Tasks);
        var ctx = new TweakContext(sys.Context.Logger, sys.Context.Backup, false, sys.Registry, sys.Processes, flaky);
        await new TelemetryTasksTweak(ctx, [A]).ApplyAsync();
        Assert.Empty(sys.Context.Backup.ForTweak(TelemetryTasksTweak.TweakId));
    }

    private sealed class FlakyScheduler(FakeTaskScheduler inner) : ITaskSchedulerBackend
    {
        public bool? IsEnabled(string folderPath, string taskName) => inner.IsEnabled(folderPath, taskName);
        public bool SetEnabled(string folderPath, string taskName, bool enabled) => false;
        public TaskWriteResult TrySetEnabled(string folderPath, string taskName, bool enabled) => TaskWriteResult.NotFound;
    }
}
