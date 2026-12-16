using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>3.5: memória em espera no Modo Jogo. Sistema falso; nenhuma memória do PC é mexida.</summary>
public sealed class MemoriaEmEsperaTests
{
    private const ulong MB = 1024 * 1024;
    private static readonly DateTime T0 = new(2026, 12, 15, 20, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(500, 2000, 16000, true)]    // pouca livre, muita em espera
    [InlineData(1023, 1024, 16000, true)]   // nos limites
    [InlineData(1024, 4000, 16000, false)]  // livre suficiente
    [InlineData(500, 1023, 16000, false)]   // pouca em espera: limpar não adiantaria
    [InlineData(500, 2000, 0, false)]       // total desconhecido
    [InlineData(500, 20000, 16000, false)]  // leitura impossível (em espera maior que o total)
    public void RegraDeQuandoLimpar(ulong freeMb, ulong standbyMb, ulong totalMb, bool expected) =>
        Assert.Equal(expected, StandbyCleaner.ShouldPurge(new MemoryLists(freeMb * MB, standbyMb * MB, totalMb * MB)));

    [Fact]
    public void LimpaNoMaximoUmaVezPorMinuto()
    {
        var c = new StandbyCleaner(new Logger(null), dryRun: false);
        int purges = 0;
        MemoryLists? Low() => new(300 * MB, 3000 * MB, 16000 * MB);
        bool Purge() { purges++; return true; }
        Assert.True(c.Tick(T0, Low, Purge));
        Assert.False(c.Tick(T0.AddSeconds(59), Low, Purge));
        Assert.True(c.Tick(T0.AddSeconds(60), Low, Purge));
        Assert.Equal((2, 2), (purges, c.Purges));
    }

    [Fact]
    public void SemLeituraRecusadaOuSimulacaoNaoLimpa()
    {
        int purges = 0;
        bool Purge() { purges++; return true; }
        var c = new StandbyCleaner(new Logger(null), dryRun: false);
        Assert.False(c.Tick(T0, () => null, Purge));
        Assert.False(c.Tick(T0, () => new MemoryLists(300 * MB, 3000 * MB, 16000 * MB), () => false));
        Assert.Equal(0, c.Purges);

        var sim = new StandbyCleaner(new Logger(null), dryRun: true);
        Assert.True(sim.Tick(T0, () => new MemoryLists(300 * MB, 3000 * MB, 16000 * MB), Purge));
        Assert.Equal(0, purges); // simulação só registra o que seria feito
        Assert.Equal(1, sim.Purges);
    }

    private sealed class Sys : IGameModeSystem
    {
        public bool GameRunning { get; set; } = true;
        public MemoryLists? Memory { get; set; } = new(300 * MB, 3000 * MB, 16000 * MB);
        public int PurgeCalls { get; private set; }
        public IReadOnlyList<RunningApp> ListProcesses() => GameRunning ? [new RunningApp(10, "jogo.exe", @"C:\Jogos\jogo.exe", true)] : [];
        public bool CloseGracefully(int pid) => false;
        public bool Reopen(string path) => false;
        public Task<IReadOnlyList<PowerScheme>> ListPlansAsync() => Task.FromResult<IReadOnlyList<PowerScheme>>([]);
        public Task<bool> SetActivePlanAsync(string guid) => Task.FromResult(false);
        public bool OnBattery => false;
        public Task FreeRamAsync() => Task.CompletedTask;
        public MemoryLists? ReadMemoryLists() => Memory;
        public bool PurgeStandby() { PurgeCalls++; return true; }
    }

    private static (GameModeService Svc, Sys Sys, Func<DateTime, DateTime> SetNow, string File) Service(bool option)
    {
        var sys = new Sys();
        var now = T0;
        string file = Path.Combine(Path.GetTempPath(), $"gueibs-gm-{Guid.NewGuid():N}.json");
        var svc = new GameModeService(sys, () => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "jogo.exe" },
            () => new GameModeOptions(false, [], false, false, PurgeStandby: option), new Logger(null), dryRun: false, file, () => now);
        return (svc, sys, t => now = t, file);
    }

    [Fact]
    public async Task ModoJogoLimpaDuranteOJogoEContaNoResumo()
    {
        var (svc, sys, setNow, file) = Service(option: true);
        try
        {
            await svc.TickAsync();             // jogo abriu
            await svc.TickAsync();             // primeira verificação durante o jogo
            setNow(T0.AddSeconds(30));
            await svc.TickAsync();             // dentro do minuto: não repete
            setNow(T0.AddSeconds(61));
            await svc.TickAsync();
            sys.Memory = new(4000 * MB, 3000 * MB, 16000 * MB);
            setNow(T0.AddSeconds(200));
            await svc.TickAsync();             // memória livre de novo: não limpa
            Assert.Equal(2, sys.PurgeCalls);
            Assert.Equal(2, svc.Session!.StandbyPurges);
            var session = svc.Session;
            sys.GameRunning = false;
            await svc.TickAsync();             // jogo fechou
            Assert.Contains("Memória em espera limpa 2 vez(es) porque faltou memória livre.", GameModeViewModel.LastSessionSummary(session));
        }
        finally { svc.Dispose(); File.Delete(file); }
    }

    [Fact]
    public async Task OpcaoDesligadaNuncaLimpa()
    {
        var (svc, sys, _, file) = Service(option: false);
        try
        {
            await svc.TickAsync();
            await svc.TickAsync();
            Assert.Equal(0, sys.PurgeCalls);
            Assert.DoesNotContain("Memória em espera", GameModeViewModel.LastSessionSummary(svc.Session!));
        }
        finally { svc.Dispose(); File.Delete(file); }
    }
}

[Collection("Localization")]
public sealed class MemoriaEmEsperaTraducaoTests
{
    [Fact]
    public void ResumoTraduzido()
    {
        var line = GameModeViewModel.LastSessionSummary(new GameModeSession { Game = "jogo.exe", StandbyPurges = 3 }).Split('\n')[1];
        var l = LocalizationService.Instance;
        try
        {
            foreach (var lang in new[] { "en", "es" })
            {
                l.SetLanguage(lang);
                Assert.False(GueibsOptimizer.Views.ScreenshotRunner.LooksPortuguese(LocalizationService.Tr(line)), $"{lang}: {line}");
            }
        }
        finally { l.SetLanguage(LocalizationService.Portuguese); }
    }
}
