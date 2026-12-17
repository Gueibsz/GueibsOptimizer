using System.Globalization;

namespace GueibsOptimizer.Services;

/// <summary>Fase 15: formatadores e cálculos do Meu PC (lógica pura, testada sem hardware).</summary>
public static class MyPcFormat
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Bytes em GB (1 casa) ou MB abaixo de 1 GB. Valor inválido vira "—".</summary>
    public static string Bytes(double bytes)
    {
        if (!double.IsFinite(bytes) || bytes < 0) return "—";
        const double mb = 1024d * 1024, gb = mb * 1024, tb = gb * 1024;
        if (bytes >= tb) return (bytes / tb).ToString("0.##", Inv) + " TB";
        if (bytes >= gb) return (bytes / gb).ToString("0.#", Inv) + " GB";
        return (bytes / mb).ToString("0", Inv) + " MB";
    }

    /// <summary>MHz: de 1000 para cima vira GHz com 2 casas ("4.35 GHz"); abaixo, "800 MHz".</summary>
    public static string Clock(double? mhz)
    {
        if (mhz is not { } v || !double.IsFinite(v) || v <= 0) return "—";
        return v >= 1000 ? (v / 1000).ToString("0.00", Inv) + " GHz" : v.ToString("0", Inv) + " MHz";
    }

    public static string Hz(int hz) => hz > 0 ? $"{hz} Hz" : "—";

    public static string Percent(double? p) => p is { } v && double.IsFinite(v) ? Math.Clamp(v, 0, 100).ToString("0", Inv) + "%" : "—";

    /// <summary>Nome comum do formato pela resolução exata; outra resolução não ganha nome (só os números).</summary>
    public static string? ResolutionName(int width, int height) => (width, height) switch
    {
        (1280, 720) or (1366, 768) => "HD",
        (1600, 900) => "HD+",
        (1920, 1080) => "Full HD",
        (1920, 1200) => "WUXGA",
        (2560, 1080) => "Full HD ultrawide",
        (2560, 1440) => "QHD",
        (2560, 1600) => "WQXGA",
        (3440, 1440) => "QHD ultrawide",
        (3840, 2160) => "4K UHD",
        (5120, 2880) => "5K",
        (7680, 4320) => "8K UHD",
        _ => null
    };

    /// <summary>Win32_PhysicalMemory.SMBIOSMemoryType (tabela 7.18.2 da especificação SMBIOS). 0/desconhecido = null.</summary>
    public static string? MemoryType(int smbiosType) => smbiosType switch
    {
        18 => "DDR",
        19 => "DDR2",
        20 => "DDR2 FB-DIMM",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => null
    };

    /// <summary>
    /// Multiplicador ESTIMADO = clock atual ÷ clock de referência (BCLK). Usa o ExtClock do Windows quando está entre
    /// 50 e 200 MHz; senão 100 MHz, o valor típico dos processadores atuais. Null se o clock não for válido.
    /// </summary>
    public static double? EstimatedMultiplier(double? clockMhz, int extClockMhz)
    {
        if (clockMhz is not { } c || !double.IsFinite(c) || c <= 0) return null;
        double bclk = extClockMhz is >= 50 and <= 200 ? extClockMhz : 100;
        return Math.Round(c / bclk, 1);
    }

    /// <summary>Contagem de núcleos de alto desempenho (P) e de eficiência (E) pela classe de eficiência de cada núcleo.
    /// Só faz sentido quando há mais de uma classe (Intel híbrida); senão null.</summary>
    public static (int P, int E)? HybridCores(IReadOnlyCollection<byte> efficiencyClassPerCore)
    {
        if (efficiencyClassPerCore.Count == 0) return null;
        byte max = efficiencyClassPerCore.Max();
        if (efficiencyClassPerCore.All(c => c == max)) return null;
        int p = efficiencyClassPerCore.Count(c => c == max);
        return (p, efficiencyClassPerCore.Count - p);
    }

    /// <summary>"usado de total" e a porcentagem; null quando o total não é conhecido.</summary>
    public static (string Text, double Percent)? UsedOf(double used, double total)
    {
        if (!double.IsFinite(used) || !double.IsFinite(total) || total <= 0 || used < 0) return null;
        used = Math.Min(used, total);
        return ($"{Bytes(used)} usados de {Bytes(total)}", used / total * 100);
    }
}

/// <summary>Buffer circular de tamanho fixo para o histórico de 60 s (sem alocar a cada amostra).</summary>
public sealed class SampleRing(int capacity)
{
    private readonly double[] _items = new double[Math.Max(1, capacity)];
    private int _start, _count;

    public int Capacity => _items.Length;
    public int Count => _count;

    public void Add(double value)
    {
        if (!double.IsFinite(value)) return;
        int end = (_start + _count) % _items.Length;
        _items[end] = value;
        if (_count < _items.Length) _count++;
        else _start = (_start + 1) % _items.Length;
    }

    public void Clear() => _start = _count = 0;

    /// <summary>Do mais antigo para o mais novo.</summary>
    public double[] ToArray()
    {
        var result = new double[_count];
        for (int i = 0; i < _count; i++) result[i] = _items[(_start + i) % _items.Length];
        return result;
    }
}
