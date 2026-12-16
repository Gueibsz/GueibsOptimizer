using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests;

/// <summary>13.3: diagnóstico de disco (lógica pura; nada é medido no PC real).</summary>
public sealed class Fase13_3_DiagnosticoDiscoTests
{
    private static List<DiskSample> Ocupado() => [new(95, 3), new(99, 4), new(90, 2)];

    [Fact]
    public void IndexadorSomaOsProcessosEAconselhaABusca()
    {
        var io = new List<ProcessIo>
        {
            new("SearchIndexer", 10, 300_000_000, "WSearch"),
            new("SearchProtocolHost", 11, 100_000_000, null),
            new("chrome", 12, 200_000_000, null),
        };
        var r = DiskDiagnosis.Analyze(Ocupado(), io, DiskKindDetected.Ssd);
        Assert.True(r.IsBusy);
        Assert.Equal(DiskCulprit.SearchIndexer, r.Culprit);
        Assert.Contains(r.Lines, l => l.Contains("Clássico"));
        Assert.Contains("SSD: o ganho costuma ser pequeno.", r.Lines);
    }

    [Fact]
    public void SysMainEmHdSugereOAjusteDoExtremo()
    {
        var r = DiskDiagnosis.Analyze(Ocupado(), [new("svchost", 5, 900, "SysMain"), new("x", 6, 100, null)], DiskKindDetected.Hdd);
        Assert.Equal(DiskCulprit.SysMain, r.Culprit);
        Assert.Contains("HD: costuma ajudar mais.", r.Lines);
    }

    [Fact]
    public void AntivirusNuncaSugereDesligar()
    {
        var r = DiskDiagnosis.Analyze(Ocupado(), [new("MsMpEng", 5, 900, null)], DiskKindDetected.Ssd);
        Assert.Equal(DiskCulprit.Antimalware, r.Culprit);
        Assert.Contains(r.Lines, l => l.Contains("Não desligue a proteção"));
    }

    [Fact]
    public void DiscoLivreNaoApontaCulpado()
    {
        var r = DiskDiagnosis.Analyze([new(5, 0), new(10, 0)], [new("SearchIndexer", 1, 900, null)], DiskKindDetected.Unknown);
        Assert.False(r.IsBusy);
        Assert.Equal(DiskCulprit.None, r.Culprit);
    }

    [Fact]
    public void CulpadoComPoucaParteDoTotalNaoEApontado()
    {
        var r = DiskDiagnosis.Analyze(Ocupado(), [new("SearchIndexer", 1, 10, null), new("jogo", 2, 990, null)], DiskKindDetected.Ssd);
        Assert.Equal(DiskCulprit.None, r.Culprit);
        Assert.Equal("jogo", r.Top[0].Name);
    }

    [Fact]
    public void NumerosInvalidosSaoIgnoradosELimitados()
    {
        var r = DiskDiagnosis.Analyze([new(double.NaN, 1), new(500, double.PositiveInfinity), new(80, 1)], [], DiskKindDetected.Ssd);
        Assert.InRange(r.BusyAverage, 0, 100);
        Assert.True(double.IsFinite(r.QueueAverage));
    }

    [Theory]
    [InlineData("https://learn.microsoft.com/x", true)]
    [InlineData("http://learn.microsoft.com/x", false)]
    [InlineData("https://evil.example/x", false)]
    [InlineData("https://user@learn.microsoft.com/x", false)]
    [InlineData("ms-settings:cortana-windowssearch", true)]
    [InlineData("ms-settings:windowsupdate-action", false)]
    [InlineData("file:///C:/Windows/System32/cmd.exe", false)]
    public void SoAbreLinksDaAllowlist(string url, bool allowed)
    {
        var f = SafeLinks.Parse(SafeLinks.ReadEmbedded("sources.json"));
        Assert.Equal(allowed, SafeLinks.IsAllowed(url, f));
    }

    [Fact]
    public void AllowlistSemCampoDesconhecido() =>
        Assert.Throws<System.IO.InvalidDataException>(() => SafeLinks.Parse("""{"version":1,"notes":"","hosts":[],"settings":[],"x":1}"""));
}
