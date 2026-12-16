using System.IO;
using System.Text;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests;

/// <summary>13.9: DISM do repositório de componentes. O DISM nunca roda no dotnet test (launcher falso ou --dry-run).</summary>
public sealed class Fase13_9_RepositorioDeComponentesTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Dism", name));

    [Fact]
    public void ParserEnUs()
    {
        var r = ComponentStore.Parse(Fixture("analyze-en-US.txt"));
        Assert.Equal(4.88 * 1024 * 1024 * 1024, r.ActualBytes!.Value, 0);
        Assert.Equal(4.38 * 1024 * 1024 * 1024, r.SharedBytes!.Value, 0);
        Assert.Equal(506.90 * 1024 * 1024, r.BackupsBytes!.Value, 0);
        Assert.Equal(279.52 * 1024, r.CacheBytes!.Value, 0);
        Assert.Equal(0, r.ReclaimablePackages);
        Assert.False(r.CleanupRecommended);
    }

    [Fact]
    public void ParserPtBrComVirgulaDecimal()
    {
        var r = ComponentStore.Parse(Fixture("analyze-pt-BR.txt"));
        Assert.Equal(9.12 * 1024 * 1024 * 1024, r.ActualBytes!.Value, 0);
        Assert.Equal(5.40 * 1024 * 1024 * 1024, r.SharedBytes!.Value, 0);
        Assert.Equal(3.15 * 1024 * 1024 * 1024 + 588.30 * 1024 * 1024, r.OverheadBytes!.Value, 0);
        Assert.Equal(3, r.ReclaimablePackages);
        Assert.True(r.CleanupRecommended);
    }

    [Fact]
    public void SaidaVaziaOuEstranhaNaoInventaNumero()
    {
        Assert.True(ComponentStore.Parse("Error: 740\nElevated permissions are required").IsEmpty);
        Assert.Null(ComponentStore.ParseSize("NaN GB"));
        Assert.Null(ComponentStore.ParseSize("-3 GB"));
        Assert.Single(ComponentStore.Describe(ComponentStore.Parse("")));
    }

    [Fact]
    public async Task NuncaResetBase()
    {
        Assert.DoesNotContain(ComponentStore.AnalyzeArgs.Concat(ComponentStore.CleanupArgs), a => a.Contains("ResetBase", StringComparison.OrdinalIgnoreCase));
        var runner = new ComponentStoreRunner(new Logger(null), dryRun: true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(["/Online", "/Cleanup-Image", "/StartComponentCleanup", "/ResetBase"], null, default));
    }

    [Fact]
    public async Task SimulacaoNaoRoda()
    {
        bool launched = false;
        var runner = new ComponentStoreRunner(new Logger(null), dryRun: true, (f, a, e, o, l, ct) => { launched = true; return Task.FromResult(0); });
        var run = await runner.RunAsync(ComponentStore.CleanupArgs, null, default);
        Assert.True(run.Simulated);
        Assert.False(launched);
    }

    [Fact]
    public async Task PassouDoTempoEncerraEDizQueFoiTempo()
    {
        var runner = new ComponentStoreRunner(new Logger(null), dryRun: false,
            async (f, a, e, o, l, ct) => { await Task.Delay(Timeout.Infinite, ct); return 0; });
        var run = await runner.RunAsync(ComponentStore.AnalyzeArgs, null, default, TimeSpan.FromMilliseconds(50));
        Assert.True(run.TimedOut);
        Assert.False(run.Cancelled);
        Assert.Equal(TimeSpan.FromMinutes(30), ComponentStore.Timeout);
    }

    [Fact]
    public async Task CancelarEncerra()
    {
        using var cts = new CancellationTokenSource();
        var runner = new ComponentStoreRunner(new Logger(null), dryRun: false,
            async (f, a, e, o, l, ct) => { await Task.Delay(Timeout.Infinite, ct); return 0; });
        var task = runner.RunAsync(ComponentStore.AnalyzeArgs, null, cts.Token);
        cts.Cancel();
        var run = await task;
        Assert.True(run.Cancelled);
    }

    /// <summary>Stdin fechado: um programa que pergunta e espera resposta recebe fim de arquivo e termina sozinho (nunca "Y").</summary>
    [Fact]
    public async Task StdinFechadoNaoTravaNumaPergunta()
    {
        var output = new StringBuilder();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        int code = await IntegrityToolRunner.LaunchAsync("cmd.exe", ["/d", "/c", "set /p R=Reiniciar agora (Y/N)? & echo resposta=[%R%]"],
            Encoding.UTF8, output, null, cts.Token);
        // Terminou antes do limite de 20 s (senão o token cancelaria): a pergunta recebeu fim de arquivo.
        Assert.Contains("resposta=", output.ToString());
    }
}
