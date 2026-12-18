using System.Text;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;
using Xunit;

namespace GueibsOptimizer.Tests;

/// <summary>16.7: sincronizar o relógio, reparar o winget e corrigir tela piscando (MPO).</summary>
public class Fase16_CorrecoesTests
{
    private sealed class ScriptedRunner(Func<string, IReadOnlyList<string>, ShellResult> answer) : IProcessRunner
    {
        public List<string> Calls { get; } = [];
        public Task<ShellResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, Encoding? outputEncoding, CancellationToken ct)
        {
            Calls.Add($"{fileName} {string.Join(' ', arguments)}");
            return Task.FromResult(answer(fileName, arguments));
        }
    }

    private static FixAction Action(string key) => FixesService.Actions.Single(a => a.Key == key);

    [Fact]
    public void AsCorrecoesNovasMostramOComandoExatoESaoDeRiscoBaixo()
    {
        Assert.Equal(["w32tm /resync"], Action("time-sync").Commands);
        Assert.Equal(["winget source reset --force", "winget source update"], Action("winget-repair").Commands);
        Assert.All(new[] { Action("time-sync"), Action("winget-repair") }, a => Assert.False(a.NeedsReboot));
    }

    [Fact]
    public async Task RelogioComServicoParadoIniciaOServicoETentaDeNovo()
    {
        using var key = new TestRegistryKey();
        int resync = 0;
        var runner = new ScriptedRunner((file, args) =>
            file == "w32tm.exe" && resync++ == 0
                ? new ShellResult(1, "The following error occurred: The service has not been started. (0x80070426)", "", false)
                : new ShellResult(0, "The command completed successfully.", "", false));
        var fixes = new FixesService(new TweakContext(key.Logger, key.Store, dryRun: false, processes: runner));
        var results = await fixes.RunAsync(Action("time-sync"), null, CancellationToken.None);
        Assert.Equal(["w32tm.exe /resync", "net.exe start w32time", "w32tm.exe /resync"], runner.Calls);
        Assert.True(results[^1].Success);
    }

    [Fact]
    public async Task RelogioComOutroErroNaoMexeNoServico()
    {
        using var key = new TestRegistryKey();
        var runner = new ScriptedRunner((_, _) => new ShellResult(1, "The computer did not resync because no time data was available.", "", false));
        var fixes = new FixesService(new TweakContext(key.Logger, key.Store, dryRun: false, processes: runner));
        var results = await fixes.RunAsync(Action("time-sync"), null, CancellationToken.None);
        Assert.Equal(["w32tm.exe /resync"], runner.Calls);
        Assert.False(results.Single().Success);
    }

    [Fact]
    public async Task WingetQueNaoRespondeGanhaADicaDaStore()
    {
        using var key = new TestRegistryKey();
        var runner = new ScriptedRunner((_, _) => new ShellResult(-1, "", "não encontrado", false));
        var fixes = new FixesService(new TweakContext(key.Logger, key.Store, dryRun: false, processes: runner));
        var results = await fixes.RunAsync(Action("winget-repair"), null, CancellationToken.None);
        Assert.Contains("Instalador de Aplicativo", results[^1].Output);

        var ok = new FixesService(new TweakContext(key.Logger, key.Store, dryRun: false,
            processes: new ScriptedRunner((_, _) => new ShellResult(0, "Done", "", false))));
        Assert.Equal(2, (await ok.RunAsync(Action("winget-repair"), null, CancellationToken.None)).Count);
    }

    [Fact]
    public void MpoUsaOValorDaNvidiaForaDoBoostEDosNiveis()
    {
        using var key = new TestRegistryKey();
        var t = DeclarativeTweakLoader.LoadDefault(key.CreateContext(dryRun: true), []).Single(x => x.Id == "gpu.mpo-off");
        Assert.False(t.InBoost);
        Assert.Equal(0, t.Points);
        var reg = t.Definition.Registry.Single();
        Assert.Equal(@"SOFTWARE\Microsoft\Windows\Dwm", reg.Path);
        Assert.Equal("OverlayTestMode", reg.Name);
        Assert.Equal(5, reg.Value.GetInt32());
        Assert.All(PerformanceLevels.All, l => Assert.False(PerformanceLevels.Includes(l, t)));
    }
}
