using GueibsOptimizer.Core;
using GueibsOptimizer.Tests.Fakes;
using Microsoft.Win32;

namespace GueibsOptimizer.Tests;

/// <summary>13.1: atraso dos menus (MenuShowDelay, REG_SZ). Registro em memória.</summary>
public sealed class Fase13_1_MenuShowDelayTests
{
    private const string Desktop = @"Control Panel\Desktop";

    [Fact]
    public async Task GravaTextoEDesfazDevolveOValorExato()
    {
        using var sys = new FakeSystem();
        sys.Registry.SetValue(RegHive.CurrentUser, Desktop, "MenuShowDelay", RegistryValueData.String("350"));
        var t = sys.Tweaks.Find("windows.menu-show-delay")!;
        Assert.False(t.IsApplied());
        await t.ApplyAsync();
        var v = sys.Registry.GetValue(RegHive.CurrentUser, Desktop, "MenuShowDelay")!;
        Assert.Equal(RegistryValueKind.String, v.Kind);
        Assert.Equal("200", v.Text);
        Assert.True(t.IsApplied());
        await t.RevertAsync();
        Assert.Equal("350", sys.Registry.GetValue(RegHive.CurrentUser, Desktop, "MenuShowDelay")!.Text);
    }

    [Fact]
    public void NaoPrometeDesempenhoEFicaForaDoBoost()
    {
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find("windows.menu-show-delay")!;
        Assert.False(t.InBoost);
        Assert.Equal(0, t.Points);
        Assert.Contains("Não muda o desempenho", t.Info.Benefit);
        Assert.DoesNotContain("FPS", t.Description);
    }
}
