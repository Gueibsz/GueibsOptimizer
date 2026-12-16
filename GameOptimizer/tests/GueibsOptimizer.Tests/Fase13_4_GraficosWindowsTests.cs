using GueibsOptimizer.Services;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests;

/// <summary>13.4: o que já existia (Modo de Jogo, HAGS, jogos em janela) e os atalhos novos para as Configurações.</summary>
public sealed class Fase13_4_GraficosWindowsTests
{
    [Theory]
    [InlineData("gaming.game-mode")]
    [InlineData("gpu.hags")]
    [InlineData("gpu.windowed-games")]
    public void AjustesQueJaExistiam(string id)
    {
        using var sys = new FakeSystem();
        Assert.NotNull(sys.Tweaks.Find(id));
    }

    [Theory]
    [InlineData("ms-settings:display-advancedgraphics")]
    [InlineData("ms-settings:gaming-gamemode")]
    public void AtalhosEstaoNaAllowlist(string uri) =>
        Assert.True(SafeLinks.IsAllowed(uri, SafeLinks.Parse(SafeLinks.ReadEmbedded("sources.json"))));
}
