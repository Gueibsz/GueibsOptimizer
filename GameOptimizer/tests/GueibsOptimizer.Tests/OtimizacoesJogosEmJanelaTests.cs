using GueibsOptimizer.Core;
using GueibsOptimizer.Services.Tweaks;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests;

/// <summary>3.3: Otimizações para jogos em janela. Registro em memória; nada do Windows real.</summary>
public sealed class OtimizacoesJogosEmJanelaTests
{
    private const string Id = "gpu.windowed-games";

    [Theory]
    [InlineData(null, "SwapEffectUpgradeEnable=1;")]
    [InlineData("", "SwapEffectUpgradeEnable=1;")]
    [InlineData("SwapEffectUpgradeEnable=0;", "SwapEffectUpgradeEnable=1;")]
    [InlineData("AutoHDREnable=0;SwapEffectUpgradeEnable=0;VRROptimizeEnable=1;", "AutoHDREnable=0;SwapEffectUpgradeEnable=1;VRROptimizeEnable=1;")]
    [InlineData("VRROptimizeEnable=1", "VRROptimizeEnable=1;SwapEffectUpgradeEnable=1;")]
    [InlineData("swapeffectupgradeenable=0;SwapEffectUpgradeEnable=0;", "SwapEffectUpgradeEnable=1;")] // repetido vira um só
    public void LigarTrocaSoAPropriaParte(string? before, string expected) =>
        Assert.Equal(expected, WindowedGamesTweak.WithEntry(before, WindowedGamesTweak.Entry, "1"));

    [Theory]
    [InlineData("SwapEffectUpgradeEnable=1;", "")]
    [InlineData("AutoHDREnable=1;SwapEffectUpgradeEnable=1;", "AutoHDREnable=1;")]
    [InlineData(null, "")]
    public void TirarAParteMantemORestante(string? before, string expected) =>
        Assert.Equal(expected, WindowedGamesTweak.WithEntry(before, WindowedGamesTweak.Entry, null));

    [Theory]
    [InlineData("SwapEffectUpgradeEnable=1;", "1")]
    [InlineData("AutoHDREnable=1; SwapEffectUpgradeEnable = 0 ;", "0")]
    [InlineData("AutoHDREnable=1;", null)]
    [InlineData(null, null)]
    public void LeOValorDaOpcao(string? settings, string? expected) =>
        Assert.Equal(expected, WindowedGamesTweak.EntryValue(settings, WindowedGamesTweak.Entry));

    private static void Seed(FakeSystem sys, RegistryValueData value) =>
        sys.Registry.Seed(RegHive.CurrentUser, WindowedGamesTweak.KeyPath, WindowedGamesTweak.ValueName, value);

    private static RegistryValueData? Read(FakeSystem sys) =>
        sys.Registry.GetValue(RegHive.CurrentUser, WindowedGamesTweak.KeyPath, WindowedGamesTweak.ValueName);

    [Fact]
    public async Task AplicarPreservaAsOutrasOpcoesEDesfazerVoltaOTextoExato()
    {
        using var sim = OsInfo.Simulate(22631);
        using var sys = new FakeSystem();
        // Formato observado no Windows ao desligar a opção em Configurações, junto com outras opções do mesmo valor.
        Seed(sys, RegistryValueData.String("AutoHDREnable=0;SwapEffectUpgradeEnable=0;"));
        var t = sys.Tweaks.Find(Id)!;
        Assert.True(t.IsApplicable());
        Assert.False(t.IsApplied());

        await t.ApplyAsync();
        Assert.True(t.IsApplied());
        Assert.Equal("AutoHDREnable=0;SwapEffectUpgradeEnable=1;", Read(sys)!.Text);

        await t.RevertAsync();
        Assert.False(t.IsApplied());
        Assert.Equal("AutoHDREnable=0;SwapEffectUpgradeEnable=0;", Read(sys)!.Text);
    }

    [Fact]
    public async Task ValorQueNaoExistiaEApagadoAoDesfazer()
    {
        using var sim = OsInfo.Simulate(22631);
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find(Id)!;
        await t.ApplyAsync();
        Assert.Equal("SwapEffectUpgradeEnable=1;", Read(sys)!.Text);
        await t.RevertAsync();
        Assert.Null(Read(sys));
    }

    [Fact]
    public async Task SemBackupTiraSoAParteDoAjuste()
    {
        using var sim = OsInfo.Simulate(22631);
        using var sys = new FakeSystem();
        Seed(sys, RegistryValueData.String("VRROptimizeEnable=1;SwapEffectUpgradeEnable=1;")); // ligado fora do app
        var t = sys.Tweaks.Find(Id)!;
        Assert.True(t.IsApplied());
        await t.RevertAsync();
        Assert.Equal("VRROptimizeEnable=1;", Read(sys)!.Text);
        Assert.False(t.IsApplied());
    }

    [Fact]
    public async Task JaLigadoNaoGravaNada()
    {
        using var sim = OsInfo.Simulate(22631);
        using var sys = new FakeSystem();
        Seed(sys, RegistryValueData.String("SwapEffectUpgradeEnable=1;"));
        await sys.Tweaks.Find(Id)!.ApplyAsync();
        Assert.Empty(sys.Registry.Writes);
    }

    [Fact]
    public void ValorDeOutroTipoNaoContaComoLigado()
    {
        using var sim = OsInfo.Simulate(22631);
        using var sys = new FakeSystem();
        Seed(sys, RegistryValueData.DWord(1));
        Assert.False(sys.Tweaks.Find(Id)!.IsApplied());
    }

    [Theory]
    [InlineData(19045, false)] // Windows 10
    [InlineData(22000, false)] // Windows 11 21H2: a opção ainda não existe
    [InlineData(22621, true)]
    [InlineData(26100, true)]
    public void SoNoWindows11_22H2OuMaisNovo(int build, bool applicable)
    {
        using var sim = OsInfo.Simulate(build);
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find(Id)!;
        Assert.Equal(applicable, t.IsApplicable());
        Assert.Equal(0, t.Points);
        Assert.False(t.InBoost);
    }
}
