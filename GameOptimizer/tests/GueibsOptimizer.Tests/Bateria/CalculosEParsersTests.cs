using GueibsOptimizer.Models;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Bateria;

/// <summary>Pontuação, FPS/1%/0.1%, parser do PresentMon, catálogo do winget, monitor de hardware e Meu PC com dados faltando.</summary>
public class CalculosEParsersTests
{
    // ---------- Pontuação 0–100 ----------

    [Fact]
    public void PontuacaoFicaSempreEntre0E100MesmoComPesosExtremos()
    {
        var rnd = new Random(1234);
        int[] extremes = [int.MinValue, -1000, -1, 0, 1, 7, 100, 1000, int.MaxValue / 2, int.MaxValue];
        for (int round = 0; round < 3000; round++)
        {
            var items = Enumerable.Range(0, rnd.Next(0, 12))
                .Select(_ => (Points: round % 3 == 0 ? extremes[rnd.Next(extremes.Length)] : rnd.Next(-5, 40), Applicable: rnd.Next(4) > 0, Applied: rnd.Next(2) == 0))
                .ToList();
            int score = ScoreCalculator.Calculate(items);
            Assert.InRange(score, 0, 100);
        }
    }

    [Fact]
    public void PontuacaoComDoisPesosGigantesNaoEstoura() =>
        Assert.InRange(ScoreCalculator.Calculate([(int.MaxValue, true, true), (int.MaxValue, true, false)]), 0, 100);

    [Fact]
    public void PontuacaoSemNadaAplicavelEZero() =>
        Assert.Equal(0, ScoreCalculator.Calculate([(10, false, true), (0, true, true), (-3, true, true)]));

    // ---------- FPS, 1% low e 0.1% low ----------

    [Fact]
    public void FpsSemQuadrosEZeroSemNaN()
    {
        var s = new FrameStats().Snapshot();
        Assert.Equal(FpsSnapshot.Empty, s);
    }

    [Fact]
    public void FpsComUmQuadroSo()
    {
        var stats = new FrameStats();
        stats.Add(10);
        var s = stats.Snapshot();
        Assert.Equal(100, s.AverageFps, 6);
        Assert.Equal(100, s.Low1Fps, 6);
        Assert.Equal(100, s.Low01Fps, 6);
        Assert.Equal(1, s.Frames);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1e9)]
    public void QuadrosInvalidosSaoIgnorados(double ms)
    {
        var stats = new FrameStats();
        stats.Add(ms);
        Assert.Equal(FpsSnapshot.Empty, stats.Snapshot());
    }

    [Fact]
    public void ExtremosDao1PorCentoE01PorCentoCorretos()
    {
        // 999 quadros de 1 ms (1000 FPS) e 1 travada de 1000 ms.
        var stats = new FrameStats(windowSeconds: 10);
        for (int i = 0; i < 999; i++) stats.Add(1);
        stats.Add(1000);
        var s = stats.Snapshot();
        Assert.Equal(1000, s.Frames);
        Assert.Equal(1000 * 1000.0 / 1999, s.AverageFps, 6);
        // 1% = 10 piores quadros: 9 de 1 ms + 1 de 1000 ms.
        Assert.Equal(10 * 1000.0 / 1009, s.Low1Fps, 6);
        // 0.1% = 1 pior quadro.
        Assert.Equal(1, s.Low01Fps, 6);
        Assert.True(s.Low01Fps <= s.Low1Fps && s.Low1Fps <= s.AverageFps);
        Assert.All(new[] { s.AverageFps, s.Low1Fps, s.Low01Fps }, v => Assert.True(double.IsFinite(v)));
    }

    [Fact]
    public void JanelaDeslizanteDescartaQuadrosAntigos()
    {
        var stats = new FrameStats(windowSeconds: 1);
        for (int i = 0; i < 100; i++) stats.Add(100); // 10 s de quadros a 10 FPS
        for (int i = 0; i < 200; i++) stats.Add(5);   // 1 s a 200 FPS
        Assert.Equal(200, stats.Snapshot().AverageFps, 6);
    }

    [Fact]
    public void PercentilComListaVaziaEUmValor()
    {
        Assert.Equal(0, FrameStats.Percentile([], 0.99));
        Assert.Equal(7, FrameStats.Percentile([7], 0.5));
    }

    // ---------- Parser do PresentMon ----------

    private static List<double> Parse(string csv, int? pid = null)
    {
        var p = new PresentMonCsv();
        return csv.Split('\n').Select(l => p.ParseLine(l.TrimEnd('\r'), pid)).Where(v => v is not null).Select(v => v!.Value).ToList();
    }

    [Fact]
    public void CsvRealDoPresentMon2()
    {
        const string csv = """
            Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,FrameTime,CPUBusy,CPUWait
            game.exe,4242,0x000001A2B3C4D5E0,DXGI,0,512,1,Hardware: Independent Flip,6.944,1.2,5.7
            game.exe,4242,0x000001A2B3C4D5E0,DXGI,0,512,1,Hardware: Independent Flip,7.100,1.3,5.8
            dwm.exe,1111,0x0000022222222222,DXGI,1,0,0,Composed: Flip,16.667,0.4,16.2
            """;
        Assert.Equal([6.944, 7.100], Parse(csv, 4242));
    }

    [Fact]
    public void CsvVazioOuSoComCabecalhoNaoDaQuadros()
    {
        Assert.Empty(Parse(string.Empty));
        Assert.Empty(Parse("Application,ProcessID,MsBetweenPresents"));
    }

    [Fact]
    public void CsvSemColunaDeFrameTimeNaoDaQuadros() =>
        Assert.Empty(Parse("Application,ProcessID,CPUBusy\ngame.exe,1,5.0\ngame.exe,1,6.0"));

    [Theory]
    [InlineData("game.exe,1")]                 // linha curta
    [InlineData("game.exe,1,abc")]             // número inválido
    [InlineData("game.exe,1,-3")]              // negativo
    [InlineData("game.exe,1,NaN")]
    [InlineData("game.exe,1,Infinity")]
    [InlineData("game.exe,1,∞")]
    [InlineData(",,,,,,")]
    [InlineData("\"game.exe\",\"1\",\"")]
    public void LinhaQuebradaEIgnoradaSemExcecao(string line)
    {
        var values = Parse("Application,ProcessID,MsBetweenPresents\n" + line);
        Assert.Empty(values);
    }

    [Fact]
    public void CabecalhoComAspasEDetectado()
    {
        var p = new PresentMonCsv();
        p.ParseLine("\"Application\",\"ProcessID\",\"msBetweenPresents\"");
        Assert.Equal("msBetweenPresents", p.FrameColumn);
        Assert.Equal(8.5, p.ParseLine("x,1,8.5"));
    }

    // ---------- Catálogo do winget ----------

    [Fact]
    public void CatalogoSemIdVazioRepetidoOuMalformadoENomesUnicos()
    {
        var apps = CatalogService.Apps;
        Assert.True(apps.Count >= 230);
        Assert.All(apps, a =>
        {
            Assert.False(string.IsNullOrWhiteSpace(a.WingetId), a.Name);
            Assert.True(CatalogParser.IsValidWingetId(a.WingetId), a.WingetId);
            Assert.False(string.IsNullOrWhiteSpace(a.Name), a.WingetId);
            Assert.False(string.IsNullOrWhiteSpace(a.Description), a.WingetId);
            Assert.Contains(a.Category, CatalogParser.Categories);
        });
        Assert.Empty(apps.GroupBy(a => a.WingetId, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key));
        Assert.Empty(apps.GroupBy(a => a.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key));
    }

    // ---------- Hardware Monitor e Meu PC com sensores ausentes ----------

    [Fact]
    public void HardwareMonitorSemNenhumSensorNaoQuebra()
    {
        var summary = HardwareSummary.From(new HardwareSnapshot(DateTime.Now, []));
        Assert.NotNull(summary);
    }

    [Fact]
    public void HardwareMonitorComSensoresSemValorNaoQuebra()
    {
        var groups = new[]
        {
            new HardwareGroup("CPU", HardwareKind.Cpu, [new HardwareReading("CPU", HardwareKind.Cpu, "CPU Package", "Temperature", null)]),
            new HardwareGroup("GPU", HardwareKind.Gpu, [new HardwareReading("GPU", HardwareKind.Gpu, "GPU Core", "Load", null)]),
            new HardwareGroup("Memória", HardwareKind.Memory, [])
        };
        var summary = HardwareSummary.From(new HardwareSnapshot(DateTime.Now, groups));
        Assert.NotNull(summary);
    }

    [Fact]
    public void MeuPcSemNadaDetectadoGeraSecoesEExportacoes()
    {
        var summary = new SystemSummary(null, [], [], string.Empty, string.Empty, [], [], string.Empty, []);
        var details = new PcDetails(summary, string.Empty, string.Empty, 0, string.Empty, [], string.Empty, string.Empty, string.Empty,
            string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, PcDetailsLogic.ComputeSlots([], []), [], []);
        var sections = PcDetailsLogic.Sections(details);
        Assert.NotEmpty(sections);
        var now = new DateTime(2026, 11, 26);
        Assert.False(string.IsNullOrWhiteSpace(PcDetailsLogic.ToText(sections, false, now)));
        Assert.False(string.IsNullOrWhiteSpace(PcDetailsLogic.ToHtml(sections, false, now)));
        Assert.False(string.IsNullOrWhiteSpace(PcDetailsLogic.ToJson(sections, false, now)));
    }
}
