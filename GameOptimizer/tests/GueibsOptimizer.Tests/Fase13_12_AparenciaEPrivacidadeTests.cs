using GueibsOptimizer.Core;
using GueibsOptimizer.Tests.Fakes;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>13.12: transparência (Preferências) e lista de idiomas (Privacidade); anúncios e animações já existiam.</summary>
public sealed class Fase13_12_AparenciaEPrivacidadeTests
{
    [Fact]
    public async Task TransparenciaFicaEmPreferenciasEDesfazVoltaAoValorExato()
    {
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find("pref.transparency-off")!;
        Assert.True(PreferencesViewModel.IsPreference(t));
        const string key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        sys.Registry.SetValue(RegHive.CurrentUser, key, "EnableTransparency", RegistryValueData.DWord(1));
        await t.ApplyAsync();
        Assert.Equal(0, sys.Registry.GetValue(RegHive.CurrentUser, key, "EnableTransparency")!.Number);
        await t.RevertAsync();
        Assert.Equal(1, sys.Registry.GetValue(RegHive.CurrentUser, key, "EnableTransparency")!.Number);
    }

    [Fact]
    public async Task ListaDeIdiomasDesfazApagaOValorQueNaoExistia()
    {
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find("privacy.language-list-off")!;
        const string key = @"Control Panel\International\User Profile";
        sys.Registry.DeleteValue(RegHive.CurrentUser, key, "HttpAcceptLanguageOptOut");
        await t.ApplyAsync();
        Assert.Equal(1, sys.Registry.GetValue(RegHive.CurrentUser, key, "HttpAcceptLanguageOptOut")!.Number);
        await t.RevertAsync();
        Assert.Null(sys.Registry.GetValue(RegHive.CurrentUser, key, "HttpAcceptLanguageOptOut"));
    }

    [Theory]
    [InlineData("privacy.ads-suggestions-off")]
    [InlineData("windows.visual-effects-performance")]
    public void JaExistiam(string id)
    {
        using var sys = new FakeSystem();
        Assert.NotNull(sys.Tweaks.Find(id));
    }
}
