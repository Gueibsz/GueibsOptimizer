using System.Diagnostics;
using System.IO;
using System.Text.Json;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>
/// 3.0: prioridade do segundo plano durante o jogo (estilo ProBalance). Tudo com um sistema falso e um relógio falso:
/// nenhum processo de verdade tem a prioridade trocada.
/// </summary>
public sealed class PrioridadeSegundoPlanoTests
{
    private static readonly DateTime T0 = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Processos falsos: CPU acumulada, prioridade e hora de início, mudados pelo teste a cada "verificação".</summary>
    private sealed class Proc(int pid, string exe, DateTime start)
    {
        public int Pid { get; } = pid;
        public string Exe { get; } = exe;
        public DateTime Start { get; } = start;
        public TimeSpan Cpu { get; set; }
        public ProcessPriorityClass Priority { get; set; } = ProcessPriorityClass.Normal;
    }

    private sealed class Sys : IGameModeSystem
    {
        public List<Proc> Procs { get; } = [];
        public List<string> Calls { get; } = [];
        public int Cores { get; set; } = 4;

        public IReadOnlyList<RunningApp> ListProcesses() => Procs.Select(p => new RunningApp(p.Pid, p.Exe, @"C:\Apps\" + p.Exe, true)).ToList();
        public bool CloseGracefully(int pid) => throw new InvalidOperationException("não deveria fechar nada");
        public bool Reopen(string path) => throw new InvalidOperationException("não deveria abrir nada");
        public Task<IReadOnlyList<PowerScheme>> ListPlansAsync() => Task.FromResult<IReadOnlyList<PowerScheme>>([]);
        public Task<bool> SetActivePlanAsync(string guid) => throw new InvalidOperationException("não deveria trocar plano");
        public bool OnBattery => false;
        public Task FreeRamAsync() => Task.CompletedTask;

        public IReadOnlyList<ProcessCpuSample> SampleCpu() =>
            Procs.Select(p => new ProcessCpuSample(p.Pid, p.Exe, p.Start, p.Cpu, p.Priority)).ToList();

        public int ProcessorCount => Cores;

        public bool TrySetPriority(int pid, DateTime start, ProcessPriorityClass priority)
        {
            Calls.Add($"{pid} {priority}");
            var p = Procs.FirstOrDefault(x => x.Pid == pid && x.Start == start);
            if (p is null) return false;
            p.Priority = priority;
            return true;
        }

        public Proc Add(int pid, string exe, DateTime? start = null)
        {
            var p = new Proc(pid, exe, start ?? T0.AddMinutes(-pid));
            Procs.Add(p);
            return p;
        }
    }

    /// <summary>Balanceador com relógio de 5 s por verificação. Uso "quente" = 4 s de CPU em 5 s com 4 núcleos = 20%.</summary>
    private sealed class Rig
    {
        public Sys Sys { get; } = new();
        public List<LogEntry> Log { get; } = [];
        public BackgroundBalancer Balancer { get; }
        public HashSet<string> Games { get; } = new(StringComparer.OrdinalIgnoreCase) { "jogo.exe" };
        public HashSet<string> Never { get; } = new(StringComparer.OrdinalIgnoreCase);
        private DateTime _now = T0;

        public Rig(bool dryRun = false)
        {
            var logger = new Logger(null);
            logger.EntryLogged += Log.Add;
            Balancer = new BackgroundBalancer(Sys, logger, dryRun);
        }

        /// <summary>Avança 5 s, soma a CPU de cada processo e faz uma verificação.</summary>
        public bool Tick(params (Proc P, double Seconds)[] cpu)
        {
            foreach (var (p, s) in cpu) p.Cpu += TimeSpan.FromSeconds(s);
            _now = _now.AddSeconds(5);
            return Balancer.Tick(_now, Games, Never);
        }
    }

    [Theory]
    [InlineData(4.0, 5.0, 4, 20.0)]
    [InlineData(1.0, 5.0, 4, 5.0)]
    [InlineData(40.0, 5.0, 4, 100.0)] // leitura absurda: limitada a 100%
    [InlineData(1.0, 0.0, 4, 0.0)]    // sem tempo decorrido: não calcula
    [InlineData(-1.0, 5.0, 4, 0.0)]   // CPU que "voltou": ignora
    [InlineData(1.0, 5.0, 0, 0.0)]
    public void PorcentagemDeCpuEDoProcessadorInteiroELimitada(double cpu, double wall, int cores, double expected) =>
        Assert.Equal(expected, BackgroundBalancer.CpuPercent(TimeSpan.FromSeconds(cpu), TimeSpan.FromSeconds(wall), cores), 3);

    [Fact]
    public void ProgramaPesadoSoEAbaixadoDepoisDeDuasVerificacoesSeguidas()
    {
        var r = new Rig();
        var hog = r.Sys.Add(10, "compactador.exe");
        r.Tick(); // base
        r.Tick((hog, 4));
        Assert.Equal(ProcessPriorityClass.Normal, hog.Priority);
        Assert.True(r.Tick((hog, 4)));
        Assert.Equal(ProcessPriorityClass.BelowNormal, hog.Priority);
        Assert.Equal(1, r.Balancer.LoweredCount);
        Assert.Single(r.Balancer.Lowered, l => l.Pid == 10 && l.ExeName == "compactador.exe");
    }

    [Fact]
    public void PicoIsoladoNaoAbaixa()
    {
        var r = new Rig();
        var p = r.Sys.Add(10, "navegador.exe");
        r.Tick();
        r.Tick((p, 4));
        r.Tick((p, 0.05));
        r.Tick((p, 4));
        Assert.Equal(ProcessPriorityClass.Normal, p.Priority);
        Assert.Empty(r.Sys.Calls);
    }

    [Fact]
    public void ProgramaAbaixoDoLimiteNaoEAbaixado()
    {
        var r = new Rig();
        var p = r.Sys.Add(10, "leve.exe");
        r.Tick();
        for (int i = 0; i < 5; i++) r.Tick((p, 1.8)); // 9% do PC
        Assert.Empty(r.Sys.Calls);
    }

    [Theory]
    [InlineData("jogo.exe")]          // o próprio jogo
    [InlineData("steam.exe")]         // lançador
    [InlineData("easyanticheat.exe")] // anti-cheat
    [InlineData("audiodg.exe")]       // Windows (áudio)
    [InlineData("gueibsoptimizer.exe")]
    [InlineData("discord.exe")]       // lista Nunca abaixar
    public void NuncaMexeEmJogoSistemaAntiCheatLancadorNemNaListaNuncaAbaixar(string exe)
    {
        var r = new Rig();
        r.Never.Add("Discord");
        var p = r.Sys.Add(10, exe);
        r.Tick();
        for (int i = 0; i < 4; i++) r.Tick((p, 4));
        Assert.Empty(r.Sys.Calls);
    }

    [Theory]
    [InlineData(ProcessPriorityClass.High)]
    [InlineData(ProcessPriorityClass.RealTime)]
    [InlineData(ProcessPriorityClass.AboveNormal)]
    [InlineData(ProcessPriorityClass.BelowNormal)]
    [InlineData(ProcessPriorityClass.Idle)]
    public void SoMexeEmProgramaComPrioridadeNormal(ProcessPriorityClass priority)
    {
        var r = new Rig();
        var p = r.Sys.Add(10, "render.exe");
        p.Priority = priority;
        r.Tick();
        for (int i = 0; i < 4; i++) r.Tick((p, 4));
        Assert.Empty(r.Sys.Calls);
        Assert.Equal(priority, p.Priority);
    }

    [Fact]
    public void VoltaParaNormalDepoisDeTresVerificacoesCalmo()
    {
        var r = new Rig();
        var hog = r.Sys.Add(10, "atualizador.exe");
        r.Tick();
        r.Tick((hog, 4));
        r.Tick((hog, 4));
        Assert.Equal(ProcessPriorityClass.BelowNormal, hog.Priority);
        r.Tick((hog, 0.1));
        r.Tick((hog, 0.1));
        Assert.Equal(ProcessPriorityClass.BelowNormal, hog.Priority);
        Assert.True(r.Tick((hog, 0.1)));
        Assert.Equal(ProcessPriorityClass.Normal, hog.Priority);
        Assert.Equal(1, r.Balancer.RestoredCount);
        Assert.Empty(r.Balancer.Lowered);
    }

    [Fact]
    public void SeAlguemTrocouAPrioridadeNoMeioOAppNaoDevolve()
    {
        var r = new Rig();
        var hog = r.Sys.Add(10, "render.exe");
        r.Tick();
        r.Tick((hog, 4));
        r.Tick((hog, 4));
        hog.Priority = ProcessPriorityClass.High; // a pessoa ou outro programa trocou
        r.Tick((hog, 0.1));
        r.Balancer.RestoreAll();
        Assert.Equal(ProcessPriorityClass.High, hog.Priority);
        Assert.Equal(["10 BelowNormal"], r.Sys.Calls);
    }

    [Fact]
    public void PidReaproveitadoPorOutroProcessoNaoETocado()
    {
        var r = new Rig();
        var hog = r.Sys.Add(10, "render.exe");
        r.Tick();
        r.Tick((hog, 4));
        r.Tick((hog, 4));
        // O processo fechou e outro abriu com o mesmo PID (hora de início diferente), já em BelowNormal por conta própria.
        r.Sys.Procs.Remove(hog);
        var other = r.Sys.Add(10, "outro.exe", T0.AddHours(1));
        other.Priority = ProcessPriorityClass.BelowNormal;
        r.Balancer.RestoreAll();
        Assert.Equal(ProcessPriorityClass.BelowNormal, other.Priority);
        Assert.Equal(["10 BelowNormal"], r.Sys.Calls);
    }

    [Fact]
    public void SimulacaoNaoTrocaNadaEDizOQueSeriaFeito()
    {
        var r = new Rig(dryRun: true);
        var hog = r.Sys.Add(10, "compactador.exe");
        r.Tick();
        r.Tick((hog, 4));
        r.Tick((hog, 4));
        r.Tick((hog, 4)); // continua quente: não repete a mensagem
        r.Balancer.RestoreAll();
        Assert.Empty(r.Sys.Calls);
        Assert.Equal(ProcessPriorityClass.Normal, hog.Priority);
        Assert.Single(r.Log, e => e.Level == LogLevel.Simulation && e.Message.Contains("compactador.exe") && e.Message.Contains("seria abaixada"));
        Assert.Single(r.Log, e => e.Level == LogLevel.Simulation && e.Message.Contains("compactador.exe voltaria para Normal"));
    }

    // --- Pelo Modo Jogo, do jogo abrir até fechar ---

    private sealed class Clock
    {
        public DateTime Now { get; set; } = T0;
    }

    private static (GameModeService Svc, Sys Sys, Clock Clock, string File) Service(bool lower, bool dryRun = false, string[]? never = null)
    {
        var sys = new Sys();
        var clock = new Clock();
        var file = Path.Combine(Path.GetTempPath(), $"gueibs-prioridade-{Guid.NewGuid():N}.json");
        var svc = new GameModeService(sys, () => new HashSet<string> { "jogo.exe" },
            () => new GameModeOptions(false, [], false, false, lower, never ?? []), new Logger(null), dryRun, file, () => clock.Now);
        return (svc, sys, clock, file);
    }

    private static async Task Step(GameModeService svc, Clock clock, params (Proc P, double Seconds)[] cpu)
    {
        foreach (var (p, s) in cpu) p.Cpu += TimeSpan.FromSeconds(s);
        clock.Now = clock.Now.AddSeconds(5);
        await svc.TickAsync();
    }

    [Fact]
    public async Task ModoJogoAbaixaDuranteOJogoEDevolveQuandoOJogoFecha()
    {
        var (svc, sys, clock, file) = Service(lower: true);
        try
        {
            var game = sys.Add(1, "jogo.exe");
            var hog = sys.Add(10, "compactador.exe");
            await Step(svc, clock);                 // jogo abriu: leitura base
            await Step(svc, clock, (hog, 4), (game, 4));
            await Step(svc, clock, (hog, 4), (game, 4));
            Assert.Equal(ProcessPriorityClass.BelowNormal, hog.Priority);
            Assert.Equal(ProcessPriorityClass.Normal, game.Priority);

            // Gravado em disco enquanto abaixado, para o caso de o app cair.
            var saved = JsonSerializer.Deserialize<GameModeSession>(File.ReadAllText(file))!;
            Assert.Single(saved.LoweredProcesses, l => l.Pid == 10);

            sys.Procs.Remove(game);                 // o jogo fechou, o compactador continua pesado
            await Step(svc, clock, (hog, 4));
            Assert.Equal(ProcessPriorityClass.Normal, hog.Priority);
            Assert.Equal(1, svc.LastSession!.LoweredCount);
            Assert.Equal(1, svc.LastSession.PriorityRestoredCount);
            Assert.False(File.Exists(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task ComAOpcaoDesligadaNadaEMexido()
    {
        var (svc, sys, clock, file) = Service(lower: false);
        try
        {
            sys.Add(1, "jogo.exe");
            var hog = sys.Add(10, "compactador.exe");
            for (int i = 0; i < 5; i++) await Step(svc, clock, (hog, 4));
            Assert.Empty(sys.Calls);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task DesligarOModoJogoNoMeioDevolveAPrioridade()
    {
        var (svc, sys, clock, file) = Service(lower: true);
        try
        {
            sys.Add(1, "jogo.exe");
            var hog = sys.Add(10, "compactador.exe");
            await Step(svc, clock);
            await Step(svc, clock, (hog, 4));
            await Step(svc, clock, (hog, 4));
            Assert.Equal(ProcessPriorityClass.BelowNormal, hog.Priority);
            await svc.StopAsync();
            Assert.Equal(ProcessPriorityClass.Normal, hog.Priority);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task ListaNuncaAbaixarDasConfiguracoesERespeitada()
    {
        var (svc, sys, clock, file) = Service(lower: true, never: ["OBS64"]);
        try
        {
            sys.Add(1, "jogo.exe");
            var obs = sys.Add(10, "obs64.exe");
            for (int i = 0; i < 5; i++) await Step(svc, clock, (obs, 4));
            Assert.Empty(sys.Calls);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task DepoisDeOAppCairAPrioridadeEDevolvidaSoParaOMesmoProcesso()
    {
        var sys = new Sys();
        var file = Path.Combine(Path.GetTempPath(), $"gueibs-prioridade-{Guid.NewGuid():N}.json");
        try
        {
            var same = sys.Add(10, "compactador.exe");
            same.Priority = ProcessPriorityClass.BelowNormal;
            var reused = sys.Add(20, "outro.exe", T0.AddHours(2)); // PID 20 gravado com outra hora de início
            reused.Priority = ProcessPriorityClass.BelowNormal;
            var session = new GameModeSession
            {
                Game = "jogo.exe",
                LoweredProcesses =
                [
                    new LoweredProcess { Pid = 10, ExeName = "compactador.exe", StartTimeUtc = same.Start },
                    new LoweredProcess { Pid = 20, ExeName = "render.exe", StartTimeUtc = T0.AddHours(-3) }
                ]
            };
            File.WriteAllText(file, JsonSerializer.Serialize(session));
            var svc = new GameModeService(sys, () => new HashSet<string>(), () => new GameModeOptions(false, [], false, false), new Logger(null), false, file);

            await svc.RecoverAsync();

            Assert.Equal(ProcessPriorityClass.Normal, same.Priority);
            Assert.Equal(ProcessPriorityClass.BelowNormal, reused.Priority);
            Assert.False(File.Exists(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void ResumoDaUltimaSessaoContaAsPrioridadesSoQuandoHouve()
    {
        var s = new GameModeSession { Game = "jogo.exe", ClosedCount = 0, ReopenedCount = 0 };
        Assert.DoesNotContain("Prioridade", GameModeViewModel.LastSessionSummary(s));
        s.LoweredCount = 2;
        s.PriorityRestoredCount = 1;
        var text = GameModeViewModel.LastSessionSummary(s);
        Assert.Contains("\nPrioridade abaixada em 2 programa(s) em segundo plano; 1 devolvida(s) pelo app", text);
        s.Simulated = true;
        Assert.DoesNotContain("Prioridade", GameModeViewModel.LastSessionSummary(s));
    }
}

/// <summary>Textos novos da 3.0 traduzidos em en/es (mexe no idioma global: fora do paralelo).</summary>
[Collection("Localization")]
public sealed class PrioridadeSegundoPlanoTraducaoTests
{
    [Fact]
    public void ResumoComPrioridadeEstaTraduzidoLinhaALinha()
    {
        var s = new GameModeSession { Game = "jogo.exe", AppliedPlan = "x", PreviousPlan = "y", ClosedCount = 1, ReopenedCount = 1, LoweredCount = 3, PriorityRestoredCount = 2 };
        var pt = GameModeViewModel.LastSessionSummary(s);
        var l = LocalizationService.Instance;
        try
        {
            foreach (var lang in new[] { "en", "es" })
            {
                l.SetLanguage(lang);
                var lines = LocalizationService.Tr(pt).Split('\n');
                Assert.Equal(2, lines.Length);
                Assert.All(lines, line => Assert.False(GueibsOptimizer.Views.ScreenshotRunner.LooksPortuguese(line), $"{lang}: {line}"));
                Assert.Contains("3", lines[1]);
            }
        }
        finally { l.SetLanguage(LocalizationService.Portuguese); }
    }
}
