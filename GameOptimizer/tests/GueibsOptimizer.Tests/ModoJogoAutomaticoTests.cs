using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;

namespace GueibsOptimizer.Tests;

/// <summary>
/// 2.9: Modo Jogo automático. Tudo roda num Windows falso (processos, planos de energia, bateria):
/// nenhum processo real é fechado e nenhum powercfg é executado.
/// </summary>
public sealed class ModoJogoAutomaticoTests : IDisposable
{
    private const string Balanced = PowerPlanTweak.BalancedGuid;
    private const string High = PowerPlanTweak.HighPerformanceGuid;
    private const string Ours = "11111111-2222-3333-4444-555555555555";

    private readonly string _sessionFile = Path.Combine(Path.GetTempPath(), $"gueibs-gamemode-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        if (File.Exists(_sessionFile)) File.Delete(_sessionFile);
    }

    private sealed class FakeSystem : IGameModeSystem
    {
        public List<RunningApp> Processes { get; } = [];
        public List<PowerScheme> Plans { get; } = [new(Balanced, "Equilibrado", true), new(High, "Alto desempenho", false)];
        public List<string> Calls { get; } = [];
        public HashSet<int> RefuseClose { get; } = [];
        public bool OnBattery { get; set; }

        public IReadOnlyList<RunningApp> ListProcesses() => Processes.ToList();

        public bool CloseGracefully(int pid)
        {
            Calls.Add($"close {pid}");
            if (RefuseClose.Contains(pid)) return false;
            Processes.RemoveAll(p => p.Pid == pid);
            return true;
        }

        public bool Reopen(string path)
        {
            Calls.Add($"reopen {path}");
            Processes.Add(new RunningApp(9000 + Processes.Count, Path.GetFileName(path), path, true));
            return true;
        }

        public Task<IReadOnlyList<PowerScheme>> ListPlansAsync() => Task.FromResult<IReadOnlyList<PowerScheme>>(Plans.ToList());

        public Task<bool> SetActivePlanAsync(string guid)
        {
            Calls.Add($"plan {guid}");
            for (int i = 0; i < Plans.Count; i++) Plans[i] = Plans[i] with { Active = Plans[i].Guid == guid };
            return Task.FromResult(true);
        }

        public Task FreeRamAsync()
        {
            Calls.Add("ram");
            return Task.CompletedTask;
        }

        public string ActivePlan => Plans.Single(p => p.Active).Guid;
        public void StartGame() => Processes.Add(new RunningApp(100, "cs2.exe", @"C:\Jogos\cs2.exe", true));
        public void StopGame() => Processes.RemoveAll(p => p.ExeName == "cs2.exe");
    }

    private static GameModeOptions Options(bool plan = true, bool reopen = true, bool ram = false, params string[] apps) =>
        new(plan, apps, reopen, ram);

    private (GameModeService Service, List<LogEntry> Log) Create(FakeSystem sys, GameModeOptions opt, bool dryRun = false)
    {
        var logger = new Logger(null);
        var log = new List<LogEntry>();
        logger.EntryLogged += log.Add;
        var svc = new GameModeService(sys, () => new HashSet<string> { "cs2.exe" }, () => opt, logger, dryRun, _sessionFile);
        return (svc, log);
    }

    private static FakeSystem WithApps()
    {
        var sys = new FakeSystem();
        sys.Processes.Add(new RunningApp(1, "chrome.exe", @"C:\Apps\chrome.exe", true));
        sys.Processes.Add(new RunningApp(2, "updater.exe", @"C:\Apps\updater.exe", false)); // sem janela
        sys.Processes.Add(new RunningApp(3, "steam.exe", @"C:\Steam\steam.exe", true));     // protegido
        return sys;
    }

    [Fact]
    public async Task JogoAbreTrocaOPlanoEFechaSoOsAppsPermitidosComJanela()
    {
        var sys = WithApps();
        var (svc, log) = Create(sys, Options(apps: ["chrome.exe", "updater.exe", "steam.exe"]));
        await svc.TickAsync();
        Assert.Null(svc.Session); // nenhum jogo aberto ainda
        Assert.Empty(sys.Calls);

        sys.StartGame();
        await svc.TickAsync();
        Assert.NotNull(svc.Session);
        Assert.Equal(High, sys.ActivePlan);
        Assert.Equal(Balanced, svc.Session!.PreviousPlan);
        Assert.Contains("close 1", sys.Calls);
        Assert.DoesNotContain("close 2", sys.Calls); // sem janela: nunca encerra à força
        Assert.DoesNotContain("close 3", sys.Calls); // lançador: nunca fecha
        Assert.Contains(log, e => e.Message.Contains("updater.exe não tem janela"));
        Assert.True(File.Exists(_sessionFile)); // sobrevive se o app cair no meio
    }

    [Fact]
    public async Task JogoFechaVoltaOPlanoEReabreOsApps()
    {
        var sys = WithApps();
        var (svc, _) = Create(sys, Options(apps: ["chrome.exe"]));
        sys.StartGame();
        await svc.TickAsync();
        sys.StopGame();
        await svc.TickAsync();

        Assert.Null(svc.Session);
        Assert.Equal(Balanced, sys.ActivePlan);
        Assert.Contains(@"reopen C:\Apps\chrome.exe", sys.Calls);
        Assert.False(File.Exists(_sessionFile));
        Assert.Equal(1, svc.LastSession!.ClosedCount);
        Assert.Equal(1, svc.LastSession.ReopenedCount);
    }

    [Fact]
    public async Task AppQueAPessoaJaReabriuNaoAbreDuasVezes()
    {
        var sys = WithApps();
        var (svc, _) = Create(sys, Options(apps: ["chrome.exe"]));
        sys.StartGame();
        await svc.TickAsync();
        sys.Processes.Add(new RunningApp(50, "chrome.exe", @"C:\Apps\chrome.exe", true));
        sys.StopGame();
        await svc.TickAsync();
        Assert.DoesNotContain(sys.Calls, c => c.StartsWith("reopen"));
    }

    [Fact]
    public async Task SemReabrirOAppFicaFechado()
    {
        var sys = WithApps();
        var (svc, _) = Create(sys, Options(reopen: false, apps: ["chrome.exe"]));
        sys.StartGame();
        await svc.TickAsync();
        sys.StopGame();
        await svc.TickAsync();
        Assert.Contains("close 1", sys.Calls);
        Assert.DoesNotContain(sys.Calls, c => c.StartsWith("reopen"));
    }

    [Fact]
    public async Task PlanoTrocadoPelaPessoaDuranteOJogoNaoEDesfeito()
    {
        var sys = WithApps();
        var (svc, log) = Create(sys, Options());
        sys.StartGame();
        await svc.TickAsync();
        await sys.SetActivePlanAsync(Balanced); // a pessoa trocou no meio
        sys.Plans.Add(new PowerScheme(Ours, PowerPlanTweak.PlanName, false));
        await sys.SetActivePlanAsync(Ours);
        sys.Calls.Clear();
        sys.StopGame();
        await svc.TickAsync();
        Assert.DoesNotContain(sys.Calls, c => c.StartsWith("plan"));
        Assert.Contains(log, e => e.Message.Contains("trocado durante o jogo"));
    }

    [Fact]
    public async Task NaBateriaOPlanoNaoETrocado()
    {
        var sys = WithApps();
        sys.OnBattery = true;
        var (svc, _) = Create(sys, Options());
        sys.StartGame();
        await svc.TickAsync();
        Assert.Equal(Balanced, sys.ActivePlan);
        Assert.Null(svc.Session!.AppliedPlan);
    }

    [Fact]
    public async Task PlanoDeDesempenhoJaAtivoNaoMudaNadaNemNoFim()
    {
        var sys = WithApps();
        await sys.SetActivePlanAsync(High);
        sys.Calls.Clear();
        var (svc, _) = Create(sys, Options());
        sys.StartGame();
        await svc.TickAsync();
        sys.StopGame();
        await svc.TickAsync();
        Assert.Empty(sys.Calls);
    }

    [Fact]
    public async Task DryRunNaoMudaNadaEDizOQueSeriaFeito()
    {
        var sys = WithApps();
        var (svc, log) = Create(sys, Options(ram: true, apps: ["chrome.exe"]), dryRun: true);
        sys.StartGame();
        await svc.TickAsync();
        sys.StopGame();
        await svc.TickAsync();
        Assert.Empty(sys.Calls);
        Assert.False(File.Exists(_sessionFile));
        Assert.Contains(log, e => e.Level == LogLevel.Simulation && e.Message.Contains("plano de energia seria trocado"));
        Assert.Contains(log, e => e.Level == LogLevel.Simulation && e.Message.Contains("chrome.exe seria fechado"));
        Assert.Contains(log, e => e.Level == LogLevel.Simulation && e.Message.Contains("seria reaberto"));
        Assert.Contains(log, e => e.Level == LogLevel.Simulation && e.Message.Contains("memória"));
        Assert.True(svc.LastSession!.Simulated);
    }

    [Fact]
    public async Task LiberarRamSoQuandoPedido()
    {
        var sys = WithApps();
        var (svc, _) = Create(sys, Options(ram: false));
        sys.StartGame();
        await svc.TickAsync();
        Assert.DoesNotContain("ram", sys.Calls);

        var sys2 = WithApps();
        var (svc2, _) = Create(sys2, Options(ram: true));
        sys2.StartGame();
        await svc2.TickAsync();
        Assert.Contains("ram", sys2.Calls);
    }

    [Fact]
    public async Task AppQueRecusaFecharNaoEReabertoNemContado()
    {
        var sys = WithApps();
        sys.RefuseClose.Add(1);
        var (svc, log) = Create(sys, Options(apps: ["chrome.exe"]));
        sys.StartGame();
        await svc.TickAsync();
        Assert.Empty(svc.Session!.ClosedApps);
        Assert.Equal(0, svc.Session.ClosedCount);
        Assert.Contains(log, e => e.Level == LogLevel.Warning && e.Message.Contains("chrome.exe não fechou"));
    }

    [Fact]
    public async Task DesligarNoMeioDoJogoDesfazNaHora()
    {
        var sys = WithApps();
        var (svc, _) = Create(sys, Options(apps: ["chrome.exe"]));
        sys.StartGame();
        await svc.TickAsync();
        await svc.StopAsync();
        Assert.Null(svc.Session);
        Assert.Equal(Balanced, sys.ActivePlan);
        Assert.Contains(@"reopen C:\Apps\chrome.exe", sys.Calls);
    }

    [Fact]
    public async Task AppCaiuNoMeioNaProximaAberturaVoltaOPlano()
    {
        var sys = WithApps();
        var (svc, _) = Create(sys, Options(apps: ["chrome.exe"]));
        sys.StartGame();
        await svc.TickAsync();
        Assert.True(File.Exists(_sessionFile));

        // Novo processo do app, depois de uma queda: o jogo já fechou.
        sys.StopGame();
        var (again, log) = Create(sys, Options());
        await again.RecoverAsync();
        Assert.Equal(Balanced, sys.ActivePlan);
        Assert.False(File.Exists(_sessionFile));
        Assert.Contains(log, e => e.Message.Contains("não terminou"));
    }

    [Fact]
    public async Task JogoDeMeusJogosTambemAbreOModoJogo()
    {
        var sys = WithApps();
        var (svc, _) = Create(sys, Options());
        svc.UpdateLibraryGames([@"eldenring.exe"]);
        sys.Processes.Add(new RunningApp(200, "eldenring.exe", @"D:\Jogos\eldenring.exe", true));
        await svc.TickAsync();
        Assert.Equal("eldenring.exe", svc.Session!.Game);
    }

    [Fact]
    public void PlanoEscolhidoNaOrdemDoAppMaximoAlto()
    {
        PowerScheme P(string guid, string name = "x") => new(guid, name, false);
        Assert.Equal(Ours, GameModeService.PickPerformancePlan([P(Balanced), P(High), P(PowerPlanTweak.UltimateGuid), P(Ours, PowerPlanTweak.PlanName)]));
        Assert.Equal(PowerPlanTweak.UltimateGuid, GameModeService.PickPerformancePlan([P(Balanced), P(High), P(PowerPlanTweak.UltimateGuid)]));
        Assert.Equal(High, GameModeService.PickPerformancePlan([P(Balanced), P(High)]));
        Assert.Null(GameModeService.PickPerformancePlan([P(Balanced)])); // nunca cria plano
    }

    [Theory]
    [InlineData("explorer.exe")]
    [InlineData("Steam")]
    [InlineData("vgc.exe")]
    [InlineData("EasyAntiCheat.exe")]
    [InlineData("MsMpEng.exe")]
    [InlineData("svchost.exe")]
    [InlineData("GueibsOptimizer.exe")]
    [InlineData("cs2.exe")]
    [InlineData("")]
    public void ListaRecusaProtegidosEJogos(string name) =>
        Assert.NotNull(GameModeService.RejectReason(name, new HashSet<string> { "cs2.exe" }));

    [Theory]
    [InlineData("chrome.exe")]
    [InlineData("Discord")]
    [InlineData("OneDrive.exe")]
    public void ListaAceitaProgramasComuns(string name) =>
        Assert.Null(GameModeService.RejectReason(name, new HashSet<string> { "cs2.exe" }));

    [Fact]
    public async Task ProtegidoPostoNaMaoNoSettingsAindaNaoEFechado()
    {
        var sys = WithApps();
        sys.Processes.Add(new RunningApp(4, "explorer.exe", @"C:\Windows\explorer.exe", true));
        var (svc, _) = Create(sys, Options(apps: ["explorer.exe", "steam.exe", "cs2.exe"]));
        sys.StartGame();
        await svc.TickAsync();
        Assert.DoesNotContain(sys.Calls, c => c.StartsWith("close"));
    }

    [Fact]
    public void OpcoesPadraoDoSettings()
    {
        var s = new AppSettings();
        Assert.False(s.GameModeEnabled);
        Assert.True(s.GameModeSwitchPowerPlan);
        Assert.True(s.GameModeReopenApps);
        Assert.False(s.GameModeFreeRam);
        Assert.Empty(s.GameModeCloseApps);
    }
}
