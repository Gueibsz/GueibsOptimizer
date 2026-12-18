using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;
using GueibsOptimizer.Tests.Fakes;
using GueibsOptimizer.ViewModels;
using Xunit;

namespace GueibsOptimizer.Tests;

/// <summary>16.1 a 16.4, 16.6, 16.8 e 16.9: ajustes novos inspirados no WinUtil.</summary>
public class Fase16_AjustesNovosTests
{
    public static readonly string[] Novos =
    [
        "windows.registry-backup", "gpu.mpo-off", "privacy.device-metadata-off", "windows.wpbt-off", "windows.long-paths",
        "pref.notifications-off", "pref.battery-percent", "pref.scrollbars-visible", "pref.explorer-this-pc",
        "pref.explorer-home-gallery-hidden", "pref.logon-blur-off", "edge.shopping-rewards-off", "edge.search-suggest-off",
        "edge.desktop-shortcut-off", "brave.extras-off", "windows.wu-drivers-off", "windows.boot-menu-f8"
    ];

    [Fact]
    public void AjustesNovosFicamForaDoBoostDosNiveisEDaPontuacao()
    {
        using var sys = new FakeSystem(dryRun: true);
        foreach (var id in Novos)
        {
            var t = sys.Tweaks.Find(id);
            Assert.NotNull(t);
            Assert.False(t!.InBoost, id);
            Assert.Equal(0, t.Points);
            Assert.NotEqual(TweakRisk.High, t.Risk);
            Assert.All(PerformanceLevels.All, l => Assert.False(PerformanceLevels.Includes(l, t), $"{id} entrou no nível {l}"));
        }
    }

    [Fact]
    public void PreferenciasNovasAparecemNaTelaDePreferencias()
    {
        using var sys = new FakeSystem(dryRun: true);
        foreach (var id in Novos.Where(i => i.StartsWith("pref.", StringComparison.Ordinal)))
            Assert.True(PreferencesViewModel.IsPreference(sys.Tweaks.Find(id)!));
        Assert.False(PreferencesViewModel.IsPreference(sys.Tweaks.Find("windows.long-paths")!));
    }

    [Theory]
    [InlineData("pref.explorer-home-gallery-hidden")]
    [InlineData("pref.battery-percent")]
    public void AjustesSoDoWindows11ViramNaoAplicaveisNoWindows10(string id)
    {
        using var sim = OsInfo.Simulate(19045);
        using var sys = new FakeSystem(dryRun: true);
        Assert.False(sys.Tweaks.Find(id)!.IsApplicable());
    }

    [Fact]
    public async Task MenuF8AplicaEDesfazApagandoOValorQueNaoExistia()
    {
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find("windows.boot-menu-f8")!;
        string before = sys.Snapshot();
        Assert.True(t.IsApplicable());
        Assert.False(t.IsApplied());

        await t.ApplyAsync();
        Assert.True(t.IsApplied());
        Assert.Contains(sys.Processes.Calls, c => c.File == "bcdedit.exe" && c.Args.SequenceEqual(BootMenuTweak.ApplyArgs));

        await t.RevertAsync();
        Assert.False(t.IsApplied());
        Assert.Contains(sys.Processes.Calls, c => c.Args.SequenceEqual(BootMenuTweak.DeleteArgs));
        Assert.Equal(before, sys.Snapshot());
        Assert.Empty(sys.Processes.Unexpected);
    }

    [Fact]
    public async Task MenuF8ComValorStandardDesfazGravandoStandard()
    {
        using var sys = new FakeSystem();
        var path = $@"BCD00000000\Objects\{FakeSystem.FakeBootEntry}\Elements\{BootMenuTweak.PolicyElement}";
        sys.Registry.Seed(RegHive.LocalMachine, path, "Element",
            RegistryValueData.FromObject(new byte[] { 1, 0, 0, 0, 0, 0, 0, 0 }, Microsoft.Win32.RegistryValueKind.Binary));
        var t = sys.Tweaks.Find("windows.boot-menu-f8")!;
        await t.ApplyAsync();
        await t.RevertAsync();
        Assert.Contains(sys.Processes.Calls, c => c.Args.SequenceEqual(BootMenuTweak.StandardArgs));
        Assert.DoesNotContain(sys.Processes.Calls, c => c.Args.SequenceEqual(BootMenuTweak.DeleteArgs));
        Assert.False(t.IsApplied());
    }

    [Fact]
    public void MenuF8SemAcessoAoBcdNaoEAplicavel()
    {
        using var key = new TestRegistryKey();
        var t = new BootMenuTweak(new TweakContext(key.Logger, key.Store, dryRun: true, new InMemoryRegistry()));
        Assert.False(t.IsApplicable());
        Assert.False(t.IsApplied());
    }

    [Fact]
    public async Task MenuF8EmSimulacaoNaoGuardaBackupNemMuda()
    {
        using var sys = new FakeSystem(dryRun: true);
        var t = sys.Tweaks.Find("windows.boot-menu-f8")!;
        await t.ApplyAsync();
        Assert.False(t.IsApplied());
        Assert.Empty(sys.Context.Backup.ForTweak(t.Id));
        Assert.DoesNotContain(sys.Processes.Calls, c => c.File == "bcdedit.exe");
    }

    [Fact]
    public void AtalhosNovosNaoAbremOExplorerComoAdministrador()
    {
        // Impressoras vai pelas Configurações (ms-settings), não por uma janela do Explorer (BUG-044).
        Assert.Contains(ShortcutsViewModel.All, s => s.Target == "ms-settings:printers");
        Assert.DoesNotContain(ShortcutsViewModel.All, s => s.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
            || s.Target.Contains("explorer", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RecursosNovosParaJogosAntigosENfs()
    {
        Assert.Contains(WindowsFeatureService.Known, f => f.FeatureName == "DirectPlay");
        Assert.Contains(WindowsFeatureService.Known, f => f.FeatureName == "ServicesForNFS-ClientOnly");
        Assert.Equal("DISM /Online /Enable-Feature /FeatureName:DirectPlay /All /NoRestart", WindowsFeatureService.CommandText("DirectPlay", true));
    }

    [Fact]
    public void ComponenteDoNovoMenuIniciarFicaProtegidoNoDebloat()
    {
        var item = DebloatRules.Match(DebloatService.Catalog, "Microsoft.StartExperiencesApp")!;
        Assert.Equal(DebloatCategory.Protected, item.Category);
    }
}
