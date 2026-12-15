using System.IO;
using System.Text.Json;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>3.1: Comparar FPS antes e depois. Quadros gerados no teste; nenhum PresentMon nem jogo de verdade.</summary>
public sealed class CompararFpsTests
{
    private static readonly DateTime T0 = new(2026, 12, 14, 20, 0, 0);

    /// <summary>Tempos de quadro em torno de 1000/fps, com variação aleatória (semente fixa) de ±jitter%.</summary>
    private static List<double> Frames(double fps, double seconds, double jitterPct = 2, int seed = 1)
    {
        var rnd = new Random(seed);
        var list = new List<double>();
        double total = 0, baseMs = 1000 / fps;
        while (total < seconds * 1000)
        {
            double ms = baseMs * (1 + (rnd.NextDouble() * 2 - 1) * jitterPct / 100);
            list.Add(ms);
            total += ms;
        }
        return list;
    }

    private static FpsMeasurement M(double fps, double seconds = 60, double jitter = 2, int seed = 1, string game = "jogo", string label = "x") =>
        FpsBenchmark.Summarize(Frames(fps, seconds, jitter, seed), game, label, T0)!;

    [Fact]
    public void ResumoTemMediaLowsDuracaoESeisPartes()
    {
        var frames = Frames(100, 60, 0);
        frames.Add(50); // um quadro de 50 ms (travada)
        var m = FpsBenchmark.Summarize(frames, "jogo", "antes", T0)!;
        Assert.Equal(6001, m.Frames);
        Assert.InRange(m.AverageFps, 99.8, 100);
        Assert.InRange(m.Low01Fps, 0, 99);         // a travada puxa o 0.1% low
        Assert.Equal(6, m.SegmentFps.Count);
        Assert.All(m.SegmentFps, s => Assert.InRange(s, 95, 101));
        Assert.InRange(m.Seconds, 60, 60.1); // 6000 × 10 ms + 50 ms = 60,05 s
        Assert.Equal("antes — jogo — 2026-12-14 20:00", m.Title);
    }

    [Fact]
    public void QuadrosInvalidosSaoDescartadosEPoucosQuadrosNaoViramMedicao()
    {
        var frames = Frames(100, 10, 0);
        frames.AddRange([double.NaN, double.PositiveInfinity, -5, 0, 9000]);
        var m = FpsBenchmark.Summarize(frames, "jogo", "x", T0)!;
        Assert.Equal(1000, m.Frames);
        Assert.Null(FpsBenchmark.Summarize(Frames(100, 2.9, 0), "jogo", "x", T0)); // 290 quadros < 300
    }

    [Fact]
    public void GanhoClaroEMelhorou()
    {
        var c = FpsBenchmark.Compare(M(100, seed: 1), M(110, seed: 2));
        Assert.Equal(FpsVerdict.Better, c.Verdict);
        Assert.StartsWith("Melhorou: FPS médio 100 → 110 (+10.0%)", c.Lines[0]);
        Assert.StartsWith("1% low:", c.Lines[1]);
        Assert.StartsWith("0.1% low:", c.Lines[2]);
    }

    [Fact]
    public void PerdaClaraEPiorou() =>
        Assert.Equal(FpsVerdict.Worse, FpsBenchmark.Compare(M(110, seed: 1), M(100, seed: 2)).Verdict);

    [Fact]
    public void DiferencaMenorQueUmFpsNuncaContaComoMudanca()
    {
        var c = FpsBenchmark.Compare(M(100, jitter: 0), M(100.5, jitter: 0));
        Assert.Equal(FpsVerdict.Same, c.Verdict);
        Assert.Contains("(±1 FPS)", c.Lines[0]);
    }

    [Fact]
    public void DiferencaDentroDaVariacaoNaoEAfirmada()
    {
        // FPS que oscila muito entre as partes (cena que muda): 100 e 104 de média não dá para separar.
        static FpsMeasurement Oscilante(double baseFps, int seed)
        {
            var frames = new List<double>();
            for (int part = 0; part < 6; part++) frames.AddRange(Frames(baseFps + (part % 2 == 0 ? -20 : 20), 10, 2, seed + part));
            return FpsBenchmark.Summarize(frames, "jogo", "x", T0)!;
        }
        var c = FpsBenchmark.Compare(Oscilante(100, 1), Oscilante(104, 10));
        Assert.Equal(FpsVerdict.Same, c.Verdict);
        Assert.StartsWith("Sem diferença que dê para afirmar", c.Lines[0]);
        Assert.True(FpsBenchmark.NoiseFps(Oscilante(100, 1), Oscilante(104, 10)) > 4);
    }

    [Fact]
    public void JogosDiferentesOuAMesmaMedicaoNaoSeComparam()
    {
        var a = M(100, game: "jogo-a");
        Assert.Equal(FpsVerdict.NotComparable, FpsBenchmark.Compare(a, M(100, game: "jogo-b")).Verdict);
        var same = FpsBenchmark.Compare(a, a);
        Assert.Equal(["Escolha duas medições diferentes."], same.Lines);
        Assert.NotEqual(FpsVerdict.NotComparable, FpsBenchmark.Compare(a, M(100, game: "JOGO-A")).Verdict);
    }

    [Fact]
    public void AvisaDuracoesDiferentesEFpsPresoNoLimite()
    {
        var c = FpsBenchmark.Compare(M(144, 30, jitter: 0), M(144, 120, jitter: 0, seed: 3));
        Assert.Contains(c.Lines, l => l.StartsWith("As medições têm durações bem diferentes (30 s e 120 s)"));
        Assert.Contains(c.Lines, l => l.StartsWith("O FPS parece preso num limite"));
        var normal = FpsBenchmark.Compare(M(100, jitter: 30), M(110, jitter: 30, seed: 4));
        Assert.DoesNotContain(normal.Lines, l => l.StartsWith("O FPS parece preso") || l.StartsWith("As medições têm durações"));
    }

    [Theory]
    [InlineData(100, 110, "+10.0%")]
    [InlineData(100, 95, "-5.0%")]
    [InlineData(0, 95, "—")]
    public void PorcentagemComSinal(double from, double to, string expected) => Assert.Equal(expected, FpsBenchmark.Pct(from, to));

    [Fact]
    public void ArquivoGuardaAs50MaisRecentesEDescartaNumerosInvalidos()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gueibs-fps-{Guid.NewGuid():N}.json");
        try
        {
            var store = new FpsMeasurementStore(path);
            store.Save(Enumerable.Range(0, 60).Select(i => new FpsMeasurement { Label = $"#{i}", Game = "jogo", TakenAt = T0.AddMinutes(i), AverageFps = 100, SegmentFps = [100] }));
            var loaded = store.Load();
            Assert.Equal(50, loaded.Count);
            Assert.Equal("#59", loaded[0].Label);

            File.WriteAllText(path, """[{"Label":"ok","Game":"j","AverageFps":90,"Low1Fps":50,"Low01Fps":40,"Seconds":60,"SegmentFps":[90]},{"Label":"ruim","Game":"j","AverageFps":-3,"SegmentFps":[]}]""");
            Assert.Equal(["ok"], store.Load().Select(m => m.Label));
            File.WriteAllText(path, "não é json");
            Assert.Empty(store.Load());
        }
        finally { File.Delete(path); }
    }

    // --- Gravação pela tela ---

    private sealed class Source : IFrameSource
    {
        public bool IsRunning { get; set; } = true;
        public string? TargetName { get; set; } = "jogo";
        public event Action<double>? FrameCaptured;
        public void Push(IEnumerable<double> frames) { foreach (var f in frames) FrameCaptured?.Invoke(f); }
    }

    private sealed class Rig : IDisposable
    {
        public Source Source { get; } = new();
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gueibs-fps-{Guid.NewGuid():N}.json");
        public DateTime Now { get; set; } = T0;
        public FpsCompareViewModel Vm { get; }
        public Rig() => Vm = new FpsCompareViewModel(Source, new FpsMeasurementStore(Path), new Logger(null), () => Now) { Duration = 30 };
        public void Dispose() { Vm.Dispose(); File.Delete(Path); }
    }

    [Fact]
    public void GravaSalvaEComparaComAMedicaoAnteriorDoMesmoJogo()
    {
        using var r = new Rig();
        r.Vm.Label = "antes";
        r.Vm.RecordCommand.Execute(null);
        Assert.True(r.Vm.IsRecording);
        r.Source.Push(Frames(100, 31, seed: 1));
        Assert.False(r.Vm.IsRecording);
        Assert.Equal("Medição salva: antes — 100 FPS médio.", r.Vm.RecordStatus);

        r.Vm.Label = "depois";
        r.Vm.RecordCommand.Execute(null);
        r.Source.Push(Frames(120, 31, seed: 2));
        Assert.Equal(2, r.Vm.Measurements.Count);
        Assert.Equal("antes", r.Vm.Before!.Label);
        Assert.Equal("depois", r.Vm.After!.Label);
        Assert.StartsWith("Melhorou: FPS médio 100 → 120", r.Vm.ComparisonLines[0]);
        Assert.InRange(r.Vm.After.Seconds, 30, 30.1); // para na duração escolhida

        // Salvo em disco: uma nova tela lê as mesmas medições.
        using var again = new FpsCompareViewModel(r.Source, new FpsMeasurementStore(r.Path), new Logger(null));
        Assert.Equal(["depois", "antes"], again.Measurements.Select(m => m.Label));
    }

    [Fact]
    public void SemNomeRecebeUmNumero()
    {
        using var r = new Rig();
        r.Vm.RecordCommand.Execute(null);
        r.Source.Push(Frames(100, 31));
        Assert.Equal("#1", r.Vm.Measurements[0].Label);
    }

    [Fact]
    public void NaoGravaSemCapturaOuSemJogo()
    {
        using var r = new Rig();
        r.Source.IsRunning = false;
        r.Vm.RecordCommand.Execute(null);
        Assert.False(r.Vm.IsRecording);
        Assert.StartsWith("Inicie a medição de FPS (Iniciar / parar)", r.Vm.RecordStatus);
        r.Source.IsRunning = true;
        r.Source.TargetName = null;
        r.Vm.RecordCommand.Execute(null);
        Assert.False(r.Vm.IsRecording);
        Assert.Equal("Nenhum jogo em primeiro plano está sendo capturado ainda.", r.Vm.RecordStatus);
    }

    [Fact]
    public void TrocarDeJanelaNoMeioDescartaAMedicao()
    {
        using var r = new Rig();
        r.Vm.RecordCommand.Execute(null);
        r.Source.Push(Frames(100, 10));
        r.Source.TargetName = "navegador";
        r.Source.Push(Frames(60, 25));
        Assert.False(r.Vm.IsRecording);
        Assert.StartsWith("O jogo saiu do primeiro plano", r.Vm.RecordStatus);
        Assert.Empty(r.Vm.Measurements);
        Assert.False(File.Exists(r.Path));
    }

    [Fact]
    public void QuadrosQueParamDeChegarOuCapturaParadaDescartam()
    {
        using var r = new Rig();
        r.Vm.RecordCommand.Execute(null);
        r.Source.Push(Frames(100, 5));
        r.Now = T0.AddSeconds(9);
        r.Vm.CheckStalled();
        Assert.True(r.Vm.IsRecording);
        r.Now = T0.AddSeconds(11);
        r.Vm.CheckStalled();
        Assert.False(r.Vm.IsRecording);
        Assert.StartsWith("Nenhum quadro chegou por 10 s", r.Vm.RecordStatus);

        r.Now = T0;
        r.Vm.RecordCommand.Execute(null);
        r.Source.IsRunning = false;
        r.Vm.CheckStalled();
        Assert.Equal("A medição de FPS foi parada; a gravação foi descartada.", r.Vm.RecordStatus);
        Assert.Empty(r.Vm.Measurements);
    }

    [Fact]
    public void CancelarEApagar()
    {
        using var r = new Rig();
        r.Vm.RecordCommand.Execute(null);
        r.Vm.CancelRecordingCommand.Execute(null);
        Assert.Equal("Gravação cancelada.", r.Vm.RecordStatus);
        r.Source.Push(Frames(100, 31)); // quadros depois do cancelar não gravam nada
        Assert.Empty(r.Vm.Measurements);

        r.Vm.RecordCommand.Execute(null);
        r.Source.Push(Frames(100, 31));
        var m = r.Vm.Measurements.Single();
        r.Vm.Before = m;
        r.Vm.RemoveCommand.Execute(m);
        Assert.Empty(r.Vm.Measurements);
        Assert.Null(r.Vm.Before);
        Assert.Empty(new FpsMeasurementStore(r.Path).Load());
    }
}

/// <summary>Textos montados pela comparação traduzidos em en/es (mexe no idioma global: fora do paralelo).</summary>
[Collection("Localization")]
public sealed class CompararFpsTraducaoTests
{
    [Fact]
    public void LinhasDaComparacaoEStatusEstaoTraduzidos()
    {
        static FpsMeasurement M(double fps, string game, double seconds, double jitter, int seed)
        {
            var rnd = new Random(seed);
            var frames = new List<double>();
            double total = 0;
            while (total < seconds * 1000) { double ms = 1000 / fps * (1 + (rnd.NextDouble() * 2 - 1) * jitter / 100); frames.Add(ms); total += ms; }
            return FpsBenchmark.Summarize(frames, game, "antes", new DateTime(2026, 12, 14))!;
        }
        var lines = new List<string>();
        lines.AddRange(FpsBenchmark.Compare(M(100, "jogo", 30, 0, 1), M(110, "jogo", 120, 0, 2)).Lines);
        lines.AddRange(FpsBenchmark.Compare(M(110, "jogo", 60, 2, 1), M(100, "jogo", 60, 2, 2)).Lines);
        lines.AddRange(FpsBenchmark.Compare(M(100, "jogo", 60, 2, 1), M(100.2, "jogo", 60, 2, 2)).Lines);
        lines.AddRange(FpsBenchmark.Compare(M(100, "jogo", 60, 2, 1), M(100, "outro", 60, 2, 2)).Lines);
        lines.Add(M(100, "jogo", 60, 2, 1).Values);
        lines.Add("Gravando jogo: 12 de 60 s. Jogue normalmente, sem trocar de janela.");
        lines.Add("Medição salva: antes — 100 FPS médio.");
        lines.Add("Poucos quadros capturados (120); a medição foi descartada. Grave por mais tempo ou confira se o jogo está em primeiro plano.");
        var l = LocalizationService.Instance;
        try
        {
            foreach (var lang in new[] { "en", "es" })
            {
                l.SetLanguage(lang);
                foreach (var line in lines)
                    Assert.False(GueibsOptimizer.Views.ScreenshotRunner.LooksPortuguese(LocalizationService.Tr(line)), $"{lang}: {line}");
            }
        }
        finally { l.SetLanguage(LocalizationService.Portuguese); }
    }
}
