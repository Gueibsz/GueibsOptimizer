using System.Globalization;
using System.IO;
using System.Text.Json;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

/// <summary>Uma medição gravada de FPS (resumo; os quadros em si não são guardados).</summary>
public sealed class FpsMeasurement
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = string.Empty;
    public string Game { get; set; } = string.Empty;
    public DateTime TakenAt { get; set; }
    public double Seconds { get; set; }
    public int Frames { get; set; }
    public double AverageFps { get; set; }
    public double Low1Fps { get; set; }
    public double Low01Fps { get; set; }

    /// <summary>FPS médio de cada parte igual da gravação (estima quanto o FPS varia sozinho).</summary>
    public List<double> SegmentFps { get; set; } = [];

    /// <summary>Nome na lista e nas caixas de escolha (só dados: rótulo, jogo e data).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Title => $"{Label} — {Game} — {TakenAt:yyyy-MM-dd HH:mm}";

    /// <summary>Números da medição na lista (a tela traduz pelo Tr).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Values => string.Format(CultureInfo.InvariantCulture, "{0:0} FPS médio · 1% low {1:0} · 0.1% low {2:0} · {3:0} s",
        AverageFps, Low1Fps, Low01Fps, Seconds);
}

public enum FpsVerdict
{
    Better,
    Worse,
    Same,
    NotComparable
}

public sealed record FpsComparison(FpsVerdict Verdict, IReadOnlyList<string> Lines);

/// <summary>
/// Comparar FPS antes e depois (3.1). Resume uma gravação de tempos de quadro do PresentMon e compara duas medições.
/// Para não chamar de "melhora" o que é variação normal, cada gravação é dividida em <see cref="Segments"/> partes de
/// mesma duração; a diferença das médias só conta quando passa de duas vezes o erro padrão das partes das duas medições.
/// </summary>
public static class FpsBenchmark
{
    public const int Segments = 6;

    /// <summary>Menos quadros que isso não dá uma medição confiável (o 0.1% low precisaria de pelo menos 1000).</summary>
    public const int MinFrames = 300;

    public static readonly int[] DurationsSeconds = [30, 60, 120];

    /// <summary>Tempo de quadro válido: número finito entre 0 e 5 s (mesmo filtro do FPS ao vivo).</summary>
    public static bool IsValidFrame(double ms) => double.IsFinite(ms) && ms > 0 && ms <= 5000;

    /// <summary>Resumo da gravação; null quando há quadros de menos.</summary>
    public static FpsMeasurement? Summarize(IReadOnlyList<double> frameTimesMs, string game, string label, DateTime takenAt)
    {
        var frames = frameTimesMs.Where(IsValidFrame).ToArray();
        if (frames.Length < MinFrames) return null;
        double total = frames.Sum();
        var sorted = frames.Order().ToArray();
        return new FpsMeasurement
        {
            Label = label,
            Game = game,
            TakenAt = takenAt,
            Seconds = Math.Round(total / 1000, 1),
            Frames = frames.Length,
            AverageFps = frames.Length * 1000.0 / total,
            Low1Fps = FrameStats.WorstFractionFps(sorted, 0.01),
            Low01Fps = FrameStats.WorstFractionFps(sorted, 0.001),
            SegmentFps = SegmentAverages(frames, total)
        };
    }

    /// <summary>FPS médio de cada parte de mesma duração (pela soma dos tempos de quadro).</summary>
    public static List<double> SegmentAverages(double[] frames, double totalMs)
    {
        var result = new List<double>(Segments);
        double size = totalMs / Segments, acc = 0;
        int count = 0, segment = 0;
        foreach (var f in frames)
        {
            acc += f;
            count++;
            if (acc >= size && segment < Segments - 1)
            {
                result.Add(count * 1000.0 / acc);
                acc = 0;
                count = 0;
                segment++;
            }
        }
        if (count > 0 && acc > 0) result.Add(count * 1000.0 / acc);
        return result;
    }

    /// <summary>Erro padrão da média das partes (0 com menos de 2 partes).</summary>
    public static double StandardError(IReadOnlyList<double> segments)
    {
        if (segments.Count < 2) return 0;
        double mean = segments.Average();
        double variance = segments.Sum(s => (s - mean) * (s - mean)) / (segments.Count - 1);
        return Math.Sqrt(variance / segments.Count);
    }

    /// <summary>Diferença que ainda é variação normal: 2 × raiz da soma dos quadrados dos erros padrão.</summary>
    public static double NoiseFps(FpsMeasurement a, FpsMeasurement b)
    {
        double ea = StandardError(a.SegmentFps), eb = StandardError(b.SegmentFps);
        return 2 * Math.Sqrt(ea * ea + eb * eb);
    }

    /// <summary>FPS praticamente sem variação entre as partes: sinal de limite (V-Sync ou limitador de quadros).</summary>
    public static bool LooksCapped(FpsMeasurement m) =>
        m.SegmentFps.Count >= 2 && m.AverageFps > 0 && StandardError(m.SegmentFps) / m.AverageFps < 0.002;

    private static string Fps(double v) => v.ToString("0", CultureInfo.InvariantCulture);

    public static string Pct(double from, double to)
    {
        if (from <= 0) return "—";
        double p = (to - from) / from * 100;
        return (p >= 0 ? "+" : "") + p.ToString("0.0", CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>Compara "antes" e "depois". As linhas estão em português; a tela passa cada uma pelo Tr.</summary>
    public static FpsComparison Compare(FpsMeasurement before, FpsMeasurement after)
    {
        if (before.Id == after.Id)
            return new(FpsVerdict.NotComparable, ["Escolha duas medições diferentes."]);
        if (!string.Equals(before.Game, after.Game, StringComparison.OrdinalIgnoreCase))
            return new(FpsVerdict.NotComparable, [$"As duas medições são de jogos diferentes ({before.Game} e {after.Game}); compare medições do mesmo jogo."]);

        // Menos de 1 FPS de diferença nunca conta como mudança, mesmo com medições muito estáveis.
        double noise = Math.Max(1, NoiseFps(before, after));
        double delta = after.AverageFps - before.AverageFps;
        string avg = $"{Fps(before.AverageFps)} → {Fps(after.AverageFps)} ({Pct(before.AverageFps, after.AverageFps)})";
        string margin = "±" + Fps(noise) + " FPS";
        var verdict = Math.Abs(delta) <= noise ? FpsVerdict.Same : delta > 0 ? FpsVerdict.Better : FpsVerdict.Worse;
        var lines = new List<string>
        {
            verdict switch
            {
                FpsVerdict.Better => $"Melhorou: FPS médio {avg}, acima da variação normal destas medições ({margin}).",
                FpsVerdict.Worse => $"Piorou: FPS médio {avg}, além da variação normal destas medições ({margin}).",
                _ => $"Sem diferença que dê para afirmar: FPS médio {avg}, dentro da variação normal destas medições ({margin})."
            },
            $"1% low: {Fps(before.Low1Fps)} → {Fps(after.Low1Fps)} ({Pct(before.Low1Fps, after.Low1Fps)}).",
            $"0.1% low: {Fps(before.Low01Fps)} → {Fps(after.Low01Fps)} ({Pct(before.Low01Fps, after.Low01Fps)}). Os lows variam mais que a média; repita a medição antes de concluir por eles."
        };
        double longer = Math.Max(before.Seconds, after.Seconds), shorter = Math.Min(before.Seconds, after.Seconds);
        if (shorter > 0 && longer / shorter > 1.5)
            lines.Add($"As medições têm durações bem diferentes ({Fps(before.Seconds)} s e {Fps(after.Seconds)} s); use a mesma duração.");
        if (LooksCapped(before) && LooksCapped(after))
            lines.Add("O FPS parece preso num limite (V-Sync ou limitador de quadros) nas duas medições; com o limite, ajustes quase nunca mudam a média. Compare o 1% low ou tire o limite para medir.");
        return new(verdict, lines);
    }
}

/// <summary>Medições salvas em fps-measurements.json (as 50 mais recentes).</summary>
public sealed class FpsMeasurementStore(string path)
{
    public const int MaxItems = 50;

    public static string DefaultPath => Path.Combine(AppPaths.DataDirectory, "fps-measurements.json");

    public string FilePath => path;

    public List<FpsMeasurement> Load()
    {
        try
        {
            if (!File.Exists(path)) return [];
            var list = JsonSerializer.Deserialize<List<FpsMeasurement>>(File.ReadAllText(path)) ?? [];
            // Arquivo pode ter sido editado à mão: números fora do normal são descartados (BUG-028).
            return list.Where(m => m is not null && double.IsFinite(m.AverageFps) && m.AverageFps > 0 && m.AverageFps < 10000
                                   && double.IsFinite(m.Low1Fps) && double.IsFinite(m.Low01Fps) && double.IsFinite(m.Seconds)
                                   && m.SegmentFps.All(double.IsFinite))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public void Save(IEnumerable<FpsMeasurement> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(items.OrderByDescending(m => m.TakenAt).Take(MaxItems).ToList(),
            new JsonSerializerOptions { WriteIndented = true }));
    }
}
