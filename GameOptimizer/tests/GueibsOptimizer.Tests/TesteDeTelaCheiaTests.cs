using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests;

/// <summary>Teste de pixels/OLED e de vazamento de luz: cores puras de verdade, navegação e textos nos 3 idiomas.</summary>
[Collection("Localization")]
public class TesteDeTelaCheiaTests
{
    [Fact]
    public void PixelsTemAsCoresPurasEOsCinzas()
    {
        var rgb = ScreenTestSequence.Pixels.Select(c => (c.R, c.G, c.B)).ToList();
        Assert.Equal(
            new (byte, byte, byte)[] { (0, 0, 0), (255, 255, 255), (255, 0, 0), (0, 255, 0), (0, 0, 255), (32, 32, 32), (128, 128, 128) },
            rgb);
    }

    [Fact]
    public void VazamentoDeLuzEPretoPuro()
    {
        var c = Assert.Single(ScreenTestSequence.LightBleed);
        Assert.Equal((0, 0, 0), (c.R, c.G, c.B));
    }

    [Fact]
    public void ProximaEAnteriorDaoAVolta()
    {
        var s = new ScreenTestSequence(ScreenTestSequence.Pixels);
        Assert.Equal("Preto", s.Current.Name);
        Assert.Equal("Cinza médio", s.Previous().Name);
        Assert.Equal("Preto", s.Next().Name);
        for (int i = 0; i < ScreenTestSequence.Pixels.Count; i++) s.Next();
        Assert.Equal(0, s.Index);
        Assert.Throws<ArgumentException>(() => new ScreenTestSequence([]));
    }

    /// <summary>As janelas carregam de verdade (XAML, recursos e eventos de clique), sem serem mostradas.</summary>
    [Fact]
    public void JanelasDoTesteDoMonitorCarregam()
    {
        int tabs = 0;
        string? hint = null;
        Regressao.Sta.Run(() =>
        {
            Regressao.Sta.EnsureApp();
            var monitor = new GueibsOptimizer.Views.MonitorTestWindow();
            tabs = FindTabs(monitor);
            var color = new GueibsOptimizer.Views.ColorTestWindow(new ScreenTestSequence(ScreenTestSequence.LightBleed));
            hint = ((System.Windows.Controls.TextBlock)((System.Windows.Controls.Border)((System.Windows.Controls.Grid)color.Content).Children[0]).Child).Text;
            Assert.Equal(System.Windows.Media.Colors.Black, ((System.Windows.Media.SolidColorBrush)color.Background).Color);
            monitor.Close();
            color.Close();
        });
        Assert.Equal(4, tabs);
        Assert.Contains("Esc: sair", hint);
        Assert.DoesNotContain("próxima cor", hint); // tela única: não há próxima cor
    }

    private static int FindTabs(System.Windows.DependencyObject root)
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            if (child is System.Windows.Controls.TabControl tc) return tc.Items.Count;
            int n = FindTabs(child);
            if (n > 0) return n;
        }
        return 0;
    }

    [Theory]
    [InlineData(LocalizationService.English)]
    [InlineData(LocalizationService.Spanish)]
    public void TextosDaTelaCheiaTemTraducao(string lang)
    {
        var table = LocalizationService.LoadEmbedded(lang);
        var keys = ScreenTestSequence.Pixels.Concat(ScreenTestSequence.LightBleed).SelectMany(c => new[] { c.Name, c.Hint })
            .Append("Clique ou Espaço: próxima cor · Esc: sair").Append("Esc: sair").Distinct();
        Assert.All(keys, k => Assert.True(table.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v), $"{lang}: sem tradução para \"{k}\""));
    }
}
