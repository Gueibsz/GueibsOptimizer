using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using GueibsOptimizer.Models;

namespace GueibsOptimizer.Services;

public enum ThermalLevel { NoReference, Ideal, Attention, Danger }

public sealed record ThermalBands(int IdealMargin, int AttentionMargin);
public sealed record ThermalLoad(double CpuPercent, int CpuSeconds, double GpuPercent);
public sealed record ThermalRange(string Id, string Kind, string Pattern, double? LimitC, string? Source, string Note);
public sealed record ThermalFile(int Version, string Notes, ThermalBands Bands, ThermalLoad Load, List<ThermalRange> Ranges);

/// <summary>
/// 13.7: temperaturas comparadas com o limite do fabricante (Data/thermal-ranges.json, com fonte).
/// Sem referência confirmada, a tela diz "sem referência". A classificação só aparece com o PC sob carga.
/// </summary>
public static class ThermalRanges
{
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string> { "cpu", "gpu", "storage", "memory", "vrm" };

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private static ThermalFile? _default;
    public static ThermalFile Default => _default ??= Parse(ReadEmbedded());

    public static string ReadEmbedded()
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames().Single(n => n.EndsWith(".thermal-ranges.json", StringComparison.OrdinalIgnoreCase));
        using var reader = new StreamReader(asm.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    /// <summary>Schema fechado (BUG-038) e conferência: ids únicos, tipos conhecidos, regex válida, limite com fonte https.</summary>
    public static ThermalFile Parse(string json)
    {
        ThermalFile f;
        try { f = JsonSerializer.Deserialize<ThermalFile>(json, Options) ?? throw new InvalidDataException("Arquivo vazio."); }
        catch (JsonException ex) { throw new InvalidDataException($"thermal-ranges.json inválido: {ex.Message}", ex); }
        var errors = new List<string>();
        if (f.Bands is null || f.Load is null || f.Ranges is null) throw new InvalidDataException("Campos obrigatórios ausentes.");
        if (f.Bands.IdealMargin <= f.Bands.AttentionMargin || f.Bands.AttentionMargin < 0) errors.Add("Faixas inválidas.");
        if (f.Load.CpuPercent is <= 0 or > 100 || f.Load.GpuPercent is <= 0 or > 100 || f.Load.CpuSeconds is <= 0 or > 600) errors.Add("Carga inválida.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in f.Ranges)
        {
            if (string.IsNullOrWhiteSpace(r.Id) || !ids.Add(r.Id)) errors.Add($"Id repetido ou vazio: {r.Id}");
            if (!Kinds.Contains(r.Kind)) errors.Add($"{r.Id}: tipo desconhecido {r.Kind}");
            try { _ = new Regex(r.Pattern); }
            catch (ArgumentException) { errors.Add($"{r.Id}: regex inválida"); }
            if (r.LimitC is { } l)
            {
                if (!double.IsFinite(l) || l is < 40 or > 150) errors.Add($"{r.Id}: limite fora do intervalo");
                if (r.Source is null || !r.Source.StartsWith("https://", StringComparison.Ordinal)) errors.Add($"{r.Id}: limite sem fonte https");
            }
            if (string.IsNullOrWhiteSpace(r.Note)) errors.Add($"{r.Id}: sem nota");
        }
        if (errors.Count > 0) throw new InvalidDataException(string.Join("; ", errors));
        return f;
    }

    /// <summary>Primeira faixa do tipo cujo padrão bate com o nome do hardware.</summary>
    public static ThermalRange? Find(ThermalFile file, string kind, string hardwareName) =>
        file.Ranges.FirstOrDefault(r => r.Kind == kind && Regex.IsMatch(hardwareName, r.Pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100)));

    public static ThermalLevel Classify(double tempC, double? limitC, ThermalBands bands)
    {
        if (limitC is not { } limit || !double.IsFinite(tempC)) return ThermalLevel.NoReference;
        if (tempC <= limit - bands.IdealMargin) return ThermalLevel.Ideal;
        if (tempC <= limit - bands.AttentionMargin) return ThermalLevel.Attention;
        return ThermalLevel.Danger;
    }

    public static string LevelText(ThermalLevel l) => l switch
    {
        ThermalLevel.Ideal => "Ideal",
        ThermalLevel.Attention => "Atenção",
        ThermalLevel.Danger => "Perigo",
        _ => "sem referência"
    };

    private static readonly string[] CpuTempSensors =
        ["CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "CCDs Average (Tdie)", "CCD1 (Tdie)", "Core (Tctl)", "Core Average", "Core Max"];
    private static readonly string[] GpuTempSensors = ["GPU Core", "GPU Hot Spot"];

    /// <summary>Uma linha por componente com temperatura: valor, nível, limite e o sensor usado.</summary>
    public static IReadOnlyList<string> Describe(ThermalFile file, HardwareSnapshot snapshot)
    {
        var lines = new List<string>();
        var all = snapshot.All;
        void Add(string label, string kind, HardwareReading? r)
        {
            if (r?.Value is not { } v || !float.IsFinite(v) || v is < -20 or > 150) return;
            var range = Find(file, kind, r.Hardware);
            var level = Classify(v, range?.LimitC, file.Bands);
            lines.Add(range?.LimitC is { } limit
                ? $"{label}: {v:0} °C · {LevelText(level)} (limite do fabricante {limit:0} °C) · sensor: {r.Sensor}"
                : $"{label}: {v:0} °C · sem referência do fabricante · sensor: {r.Sensor}");
        }
        Add("CPU", "cpu", Pick(all.Where(r => r.Kind == HardwareKind.Cpu), CpuTempSensors));
        Add("GPU", "gpu", Pick(HardwareSummary.MainGpu(all.Where(r => r.Kind == HardwareKind.Gpu)), GpuTempSensors));
        foreach (var disk in all.Where(r => r.Kind == HardwareKind.Storage).GroupBy(r => r.Hardware))
            Add(disk.Key, "storage", Pick(disk, ["Temperature", "Composite Temperature"]));
        foreach (var mem in all.Where(r => r.Kind == HardwareKind.Memory && r.SensorType == "Temperature").GroupBy(r => r.Sensor))
            Add("Memória", "memory", mem.First());
        return lines;
    }

    private static HardwareReading? Pick(IEnumerable<HardwareReading> readings, string[] preferred)
    {
        var temps = readings.Where(r => r.SensorType == "Temperature" && r.Value is not null).ToList();
        foreach (var name in preferred)
            if (temps.FirstOrDefault(r => r.Sensor.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;
        return temps.FirstOrDefault();
    }
}

/// <summary>
/// "Sob carga": CPU acima do limite por N segundos seguidos, ou GPU acima do limite agora.
/// O relógio vem de fora (o horário do snapshot), então os testes não esperam de verdade.
/// </summary>
public sealed class ThermalLoadGate(ThermalLoad load)
{
    private DateTime? _cpuHighSince;

    public bool Update(DateTime now, float? cpuLoad, float? gpuLoad)
    {
        bool cpuHigh = cpuLoad is { } c && float.IsFinite(c) && c > load.CpuPercent;
        if (!cpuHigh) _cpuHighSince = null;
        else _cpuHighSince ??= now;
        bool cpuSustained = _cpuHighSince is { } since && now - since >= TimeSpan.FromSeconds(load.CpuSeconds);
        bool gpuHigh = gpuLoad is { } g && float.IsFinite(g) && g > load.GpuPercent;
        return cpuSustained || gpuHigh;
    }
}
