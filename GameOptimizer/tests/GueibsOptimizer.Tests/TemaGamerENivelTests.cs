using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;
using GueibsOptimizer.Views;

namespace GueibsOptimizer.Tests;

/// <summary>Tema Gamer (contraste e degradê) e progresso do nível no Painel (100% quando o nível está completo).</summary>
public class TemaGamerENivelTests
{
    private static string GamerPalette()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".github"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "GameOptimizer", "src", "GueibsOptimizer", "Resources", "Palette.Gamer.xaml"));
    }

    private static Color Solid(string xaml, string key)
    {
        var m = Regex.Match(xaml, $"<SolidColorBrush x:Key=\"{key}\" Color=\"(#[0-9A-Fa-f]{{8}})\"");
        Assert.True(m.Success, key);
        return (Color)ColorConverter.ConvertFromString(m.Groups[1].Value);
    }

    [Theory]
    [InlineData("TextBrush")]
    [InlineData("TextMutedBrush")]
    [InlineData("SuccessBrush")]
    [InlineData("WarningBrush")]
    [InlineData("DangerBrush")]
    public void TextosDoTemaGamerTemContrasteSobreFundoECartao(string key)
    {
        string xaml = GamerPalette();
        var color = Solid(xaml, key);
        foreach (var bg in new[] { "BgBrush", "SurfaceBrush", "SurfaceAltBrush" })
            Assert.True(ColorMath.ContrastRatio(color, Solid(xaml, bg)) >= 4.5, $"{key} sobre {bg}");
    }

    [Fact]
    public void DegradeDoBotaoMantemContrasteDoTextoEmTodasAsCoresDaPaleta()
    {
        foreach (var option in ThemeService.Palette)
        {
            Assert.True(ColorMath.TryParseHex(option.Hex, out var accent));
            var p = AccentPalette.From(accent, Solid(GamerPalette(), "BgBrush"), isDark: true);
            var second = ThemeService.GamerSecondColor(p.Accent, p.OnAccent);
            double needed = Math.Min(AccentPalette.MinTextContrast, ColorMath.ContrastRatio(p.OnAccent, p.Accent));
            Assert.True(ColorMath.ContrastRatio(p.OnAccent, second) >= needed - 0.01, option.Name);
        }
    }

    [Fact]
    public void GirarMatizMantemCinzaEGiraCores()
    {
        Assert.Equal(Color.FromRgb(128, 128, 128), ColorMath.RotateHue(Color.FromRgb(128, 128, 128), 90));
        Assert.Equal(Color.FromRgb(0, 255, 0), ColorMath.RotateHue(Color.FromRgb(255, 0, 0), 120));
        Assert.Equal(Color.FromRgb(255, 0, 0), ColorMath.RotateHue(Color.FromRgb(255, 0, 0), 360));
    }

    [Fact]
    public void TemaGamerFicaSalvoNasConfiguracoes()
    {
        var s = new AppSettings { Theme = AppTheme.Gamer };
        SettingsService.Sanitize(s);
        Assert.Equal(AppTheme.Gamer, s.Theme);
    }

    [Fact]
    public void ProgressoDoNivelChegaA100QuandoONivelEstaCompleto()
    {
        var low = new FakeTweak("low", 100);
        var other = new FakeTweak("other", 10);
        var states = new[] { new TweakState(low, true, true), new TweakState(other, false, false) };
        var p = PerformanceLevels.Progress(states);
        Assert.NotNull(p.Level);
        Assert.Equal(p.Total, p.Applied);
        Assert.Equal($"Nível {PerformanceLevels.Text(p.Level)} completo: 1/1 (100%)", DashboardText.LevelLine(p.Level, p.Applied, p.Total));
    }

    [Fact]
    public void SemNivelCompletoMostraOProgressoDoBaixo()
    {
        var low = new FakeTweak("low", 100);
        var p = PerformanceLevels.Progress([new TweakState(low, true, false)]);
        Assert.Null(p.Level);
        Assert.Equal((0, 1), (p.Applied, p.Total));
        Assert.Equal("Nível Baixo: 0/1 (0%)", DashboardText.LevelLine(p.Level, p.Applied, p.Total));
    }
}
