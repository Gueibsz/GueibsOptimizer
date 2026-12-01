using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-047: no --dry-run, o Modo Jogo só fingia fechar o programa; ao fim do jogo ele continuava aberto e o passo de
/// reabrir achava que "a pessoa já tinha aberto de novo", então a simulação não dizia que o programa seria reaberto.
/// Na simulação, o fim da sessão sempre diz o que seria feito.
/// </summary>
public sealed class Bug047_SimulacaoDoModoJogoDizQueReabriria
{
    private sealed class Sys : IGameModeSystem
    {
        public List<RunningApp> Processes { get; } =
        [
            new(1, "chrome.exe", @"C:\Apps\chrome.exe", true),
            new(100, "cs2.exe", @"C:\Jogos\cs2.exe", true)
        ];
        public IReadOnlyList<RunningApp> ListProcesses() => Processes.ToList();
        public bool CloseGracefully(int pid) => throw new InvalidOperationException("simulação não fecha nada");
        public bool Reopen(string path) => throw new InvalidOperationException("simulação não abre nada");
        public Task<IReadOnlyList<PowerScheme>> ListPlansAsync() => Task.FromResult<IReadOnlyList<PowerScheme>>([]);
        public Task<bool> SetActivePlanAsync(string guid) => throw new InvalidOperationException("simulação não troca plano");
        public bool OnBattery => false;
        public Task FreeRamAsync() => Task.CompletedTask;
    }

    [Fact]
    public async Task FimDaSessaoSimuladaDizQueOProgramaSeriaReaberto()
    {
        var sys = new Sys();
        var logger = new Logger(null);
        var log = new List<LogEntry>();
        logger.EntryLogged += log.Add;
        var svc = new GameModeService(sys, () => new HashSet<string> { "cs2.exe" },
            () => new GameModeOptions(false, ["chrome.exe"], true, false), logger, dryRun: true,
            Path.Combine(Path.GetTempPath(), $"gueibs-bug047-{Guid.NewGuid():N}.json"));

        await svc.TickAsync();
        sys.Processes.RemoveAll(p => p.ExeName == "cs2.exe");
        await svc.TickAsync();

        Assert.Contains(log, e => e.Level == LogLevel.Simulation && e.Message.Contains("chrome.exe seria reaberto"));
    }
}
