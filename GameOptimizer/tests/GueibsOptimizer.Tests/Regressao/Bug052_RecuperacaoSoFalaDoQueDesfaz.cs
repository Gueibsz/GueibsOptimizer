using System.IO;
using System.Text.Json;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-052: no autoteste real da 3.0, a recuperação depois de o app cair dizia "Voltando o plano de energia" numa sessão
/// em que o plano nunca foi trocado (só a prioridade). O aviso diz só o que de fato vai ser desfeito.
/// </summary>
public sealed class Bug052_RecuperacaoSoFalaDoQueDesfaz
{
    private sealed class Sys : IGameModeSystem
    {
        public IReadOnlyList<RunningApp> ListProcesses() => [];
        public bool CloseGracefully(int pid) => false;
        public bool Reopen(string path) => false;
        public Task<IReadOnlyList<PowerScheme>> ListPlansAsync() => Task.FromResult<IReadOnlyList<PowerScheme>>([]);
        public Task<bool> SetActivePlanAsync(string guid) => Task.FromResult(false);
        public bool OnBattery => false;
        public Task FreeRamAsync() => Task.CompletedTask;
    }

    private static async Task<List<LogEntry>> Recover(GameModeSession session)
    {
        var file = Path.Combine(Path.GetTempPath(), $"gueibs-bug052-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(file, JsonSerializer.Serialize(session));
            var logger = new Logger(null);
            var log = new List<LogEntry>();
            logger.EntryLogged += log.Add;
            await new GameModeService(new Sys(), () => new HashSet<string>(), () => new GameModeOptions(false, [], false, false), logger, false, file).RecoverAsync();
            return log;
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task SemPlanoTrocadoNaoDizQueVoltaOPlano()
    {
        var log = await Recover(new GameModeSession
        {
            Game = "jogo.exe",
            LoweredProcesses = [new LoweredProcess { Pid = 10, ExeName = "pesado.exe", StartTimeUtc = DateTime.UtcNow }]
        });
        Assert.DoesNotContain(log, e => e.Message.Contains("plano de energia"));
        Assert.Contains(log, e => e.Message.Contains("prioridade"));
    }

    [Fact]
    public async Task ComPlanoTrocadoDizQueVoltaOPlano()
    {
        var log = await Recover(new GameModeSession { Game = "jogo.exe", PreviousPlan = "a", AppliedPlan = "b" });
        Assert.Contains(log, e => e.Message.Contains("plano de energia"));
    }
}
