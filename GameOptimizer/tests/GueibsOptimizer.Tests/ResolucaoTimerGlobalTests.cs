using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests;

/// <summary>3.4: Extremo: resolução do timer global. Registro em memória; nada do Windows real.</summary>
public sealed class ResolucaoTimerGlobalTests
{
    private const string Id = "extreme.global-timer-resolution";
    private const string Key = @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel";
    private const string Value = "GlobalTimerResolutionRequests";

    [Fact]
    public void SoNoNivelExtremoForaDoBoostEComAvisoDeReinicio()
    {
        using var sim = OsInfo.Simulate(22631);
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find(Id)!;
        Assert.True(PerformanceLevels.IsExtreme(t));
        Assert.False(t.InBoost);
        Assert.Equal(0, t.Points);
        Assert.Equal(Models.TweakRisk.High, t.Risk);
        Assert.StartsWith("Requer reinício para ter efeito.", t.Notice);
        Assert.Contains("não documentado", t.Notice);
        foreach (var level in PerformanceLevels.All.Where(l => l != PerformanceLevel.Extremo))
            Assert.False(PerformanceLevels.Includes(level, t), $"{level} não pode incluir o timer global");
    }

    [Fact]
    public async Task AplicaODwordEDesfazerApagaOValorQueNaoExistia()
    {
        using var sim = OsInfo.Simulate(22631);
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find(Id)!;
        Assert.False(t.IsApplied());
        await t.ApplyAsync();
        Assert.True(t.IsApplied());
        Assert.Equal(RegistryValueData.DWord(1).Display(), sys.Registry.GetValue(RegHive.LocalMachine, Key, Value)!.Display());
        await t.RevertAsync();
        Assert.Null(sys.Registry.GetValue(RegHive.LocalMachine, Key, Value));
        Assert.False(t.IsApplied());
    }

    [Theory]
    [InlineData(19045, false)] // Windows 10: o valor não existe
    [InlineData(22000, true)]
    [InlineData(26100, true)]
    public void SoNoWindows11(int build, bool applicable)
    {
        using var sim = OsInfo.Simulate(build);
        using var sys = new FakeSystem();
        Assert.Equal(applicable, sys.Tweaks.Find(Id)!.IsApplicable());
    }
}
