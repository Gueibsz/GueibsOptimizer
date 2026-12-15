using System.Globalization;

namespace GueibsOptimizer.Services;

/// <summary>Um driver carregado no kernel: endereço inicial e nome do arquivo.</summary>
public sealed record KernelModule(ulong Base, string Name);

/// <summary>Encontra o driver de um endereço de rotina: o módulo com o maior endereço inicial menor ou igual a ele.</summary>
public sealed class DriverMap
{
    private readonly ulong[] _bases;
    private readonly string[] _names;

    public DriverMap(IEnumerable<KernelModule> modules)
    {
        var sorted = modules.Where(m => m.Base != 0).OrderBy(m => m.Base).ToArray();
        _bases = sorted.Select(m => m.Base).ToArray();
        _names = sorted.Select(m => m.Name).ToArray();
    }

    public int Count => _bases.Length;

    /// <summary>Nome do driver; "?" quando o endereço fica antes do primeiro módulo ou não há lista.</summary>
    public string Resolve(ulong address)
    {
        int i = Array.BinarySearch(_bases, address);
        if (i < 0) i = ~i - 1;
        return i >= 0 ? _names[i] : "?";
    }
}

public sealed record DriverLatency(string Driver, long DpcCount, long IsrCount, double MaxDpcUs, double MaxIsrUs, double TotalUs, long Over1Ms)
{
    public double MaxUs => Math.Max(MaxDpcUs, MaxIsrUs);

    /// <summary>Números do driver na lista (a tela traduz pelo Tr).</summary>
    public string Values => string.Format(CultureInfo.InvariantCulture,
        "maior DPC {0:0} µs · maior ISR {1:0} µs · {2} execuções · {3} acima de 1 ms", MaxDpcUs, MaxIsrUs, DpcCount + IsrCount, Over1Ms);
}

public enum DpcVerdict
{
    Good,
    AboveGuideline,
    Stutter,
    NoData
}

public sealed record DpcReport(
    double Seconds,
    int Processors,
    long DpcCount,
    long IsrCount,
    double HighestDpcUs,
    double HighestIsrUs,
    double CpuPercent,
    long EventsLost,
    DpcVerdict Verdict,
    IReadOnlyList<DriverLatency> Drivers,
    IReadOnlyList<string> Lines);

/// <summary>
/// 3.2: Medidor de DPC/ISR. Soma, por rotina, quanto tempo cada execução de DPC (chamada de procedimento adiada) e ISR
/// (rotina de interrupção) levou no kernel, e resume por driver. Os limites de referência são os da Microsoft para quem
/// escreve drivers (ISR até 25 µs, DPC até 100 µs); 1 ms é o critério do app para avisar que pode causar engasgos.
/// </summary>
public sealed class DpcIsrAnalyzer
{
    public const double IsrGuidelineUs = 25;
    public const double DpcGuidelineUs = 100;
    public const double StutterUs = 1000;

    /// <summary>Execução maior que isso é leitura errada (relógio ou evento corrompido) e é descartada.</summary>
    public const double MaxPlausibleUs = 1_000_000;

    private sealed class Stat
    {
        public long DpcCount, IsrCount, Over1Ms;
        public double MaxDpc, MaxIsr, Total;
    }

    private readonly Dictionary<ulong, Stat> _byRoutine = [];

    public long Discarded { get; private set; }

    /// <summary>Uma execução de DPC ou ISR (µs). Chamado pela thread do ETW; não é seguro para várias threads.</summary>
    public void Add(bool isr, ulong routine, double microseconds)
    {
        if (!double.IsFinite(microseconds) || microseconds < 0 || microseconds > MaxPlausibleUs)
        {
            Discarded++;
            return;
        }
        if (!_byRoutine.TryGetValue(routine, out var s)) _byRoutine[routine] = s = new Stat();
        if (isr)
        {
            s.IsrCount++;
            if (microseconds > s.MaxIsr) s.MaxIsr = microseconds;
        }
        else
        {
            s.DpcCount++;
            if (microseconds > s.MaxDpc) s.MaxDpc = microseconds;
        }
        s.Total += microseconds;
        if (microseconds > StutterUs) s.Over1Ms++;
    }

    public DpcReport Report(DriverMap map, double seconds, int processors, long eventsLost = 0)
    {
        var drivers = _byRoutine
            .GroupBy(kv => map.Resolve(kv.Key), StringComparer.OrdinalIgnoreCase)
            .Select(g => new DriverLatency(g.Key,
                g.Sum(x => x.Value.DpcCount), g.Sum(x => x.Value.IsrCount),
                g.Max(x => x.Value.MaxDpc), g.Max(x => x.Value.MaxIsr),
                g.Sum(x => x.Value.Total), g.Sum(x => x.Value.Over1Ms)))
            .OrderByDescending(d => d.MaxUs).ThenByDescending(d => d.TotalUs)
            .ToList();
        long dpc = drivers.Sum(d => d.DpcCount), isr = drivers.Sum(d => d.IsrCount);
        double maxDpc = drivers.Count == 0 ? 0 : drivers.Max(d => d.MaxDpcUs);
        double maxIsr = drivers.Count == 0 ? 0 : drivers.Max(d => d.MaxIsrUs);
        double cpu = seconds > 0 && processors > 0 ? drivers.Sum(d => d.TotalUs) / (seconds * processors * 1e6) * 100 : 0;
        var verdict = dpc + isr == 0 ? DpcVerdict.NoData
            : Math.Max(maxDpc, maxIsr) > StutterUs ? DpcVerdict.Stutter
            : maxDpc > DpcGuidelineUs || maxIsr > IsrGuidelineUs ? DpcVerdict.AboveGuideline
            : DpcVerdict.Good;
        return new DpcReport(seconds, processors, dpc, isr, maxDpc, maxIsr, cpu, eventsLost, verdict, drivers,
            Lines(verdict, drivers, maxDpc, maxIsr, cpu, eventsLost, Discarded));
    }

    private static string Us(double v) => v.ToString("0", CultureInfo.InvariantCulture);

    /// <summary>Linhas do resultado em português; a tela passa cada uma pelo Tr.</summary>
    private static List<string> Lines(DpcVerdict verdict, List<DriverLatency> drivers, double maxDpc, double maxIsr, double cpu, long lost, long discarded)
    {
        var lines = new List<string>();
        if (verdict == DpcVerdict.NoData)
        {
            lines.Add("Nenhuma execução de DPC ou ISR foi registrada; a medição não serve. Tente de novo.");
            return lines;
        }
        var worst = drivers[0];
        lines.Add(verdict switch
        {
            DpcVerdict.Stutter => $"Pode causar engasgos: {worst.Driver} levou {Us(worst.MaxUs)} µs numa execução (acima de 1 ms).",
            DpcVerdict.AboveGuideline => $"Acima da recomendação da Microsoft, sem passar de 1 ms: o maior foi {worst.Driver}, com {Us(worst.MaxUs)} µs. Normalmente não dá para perceber.",
            _ => "Bom: nenhum driver passou da recomendação da Microsoft (ISR até 25 µs, DPC até 100 µs)."
        });
        lines.Add($"Maior DPC: {Us(maxDpc)} µs. Maior ISR: {Us(maxIsr)} µs. Tempo total em DPC/ISR: {cpu.ToString("0.00", CultureInfo.InvariantCulture)}% da CPU.");
        if (verdict != DpcVerdict.Good && DpcAdvice.For(worst.Driver) is { } advice) lines.Add(advice);
        if (lost > 0)
            lines.Add($"O Windows perdeu {lost} eventos durante a medição (PC muito ocupado); os números podem estar incompletos.");
        if (discarded > 0)
            lines.Add($"{discarded} leituras impossíveis foram descartadas.");
        return lines;
    }
}

/// <summary>Dica por tipo de driver (pelo nome do arquivo). Só sugere; o app não mexe em drivers.</summary>
public static class DpcAdvice
{
    private static readonly (string[] Names, string Advice)[] Groups =
    [
        (["ndis.sys", "tcpip.sys", "netio.sys", "wdiwifi.sys", "netwtw", "netwbw", "rt640x64.sys", "rtwlane", "e1d", "e1r", "e2f", "rtux64w10.sys", "athw", "mtkwl", "bcmwl"],
            "Driver de rede: atualize o driver da placa de rede ou do Wi-Fi pelo site do fabricante. Para confirmar, meça de novo com o Wi-Fi desligado ou o cabo desconectado."),
        (["nvlddmkm.sys", "amdkmdag.sys", "atikmdag.sys", "igdkmd64.sys", "igdkmdn64.sys", "igdkmdnd64.sys", "dxgkrnl.sys"],
            "Driver de vídeo: instale a versão mais recente do site da NVIDIA, AMD ou Intel. Picos durante a troca de jogo ou de resolução são esperados; repita a medição com o jogo já aberto."),
        (["storport.sys", "stornvme.sys", "storahci.sys", "iastor", "iaStorAC.sys", "iaStorA.sys", "amdsata", "rcraid", "nvme"],
            "Driver de disco: atualize o driver do controlador (chipset ou Intel RST/AMD) e o firmware do SSD pelo fabricante."),
        (["portcls.sys", "hdaudbus.sys", "hdaudio.sys", "ks.sys", "rtkvhd64.sys", "rtkvhd", "nahimicservice"],
            "Driver de áudio: atualize o driver de áudio pelo fabricante da placa-mãe ou do notebook e desative efeitos de áudio que você não usa."),
        (["usbxhci.sys", "usbport.sys", "usbhub3.sys", "ucx01000.sys", "hidusb.sys", "hidclass.sys"],
            "Driver USB: troque o dispositivo de porta (de preferência uma porta traseira, direto na placa-mãe) e atualize o chipset pelo fabricante."),
        (["acpi.sys", "intelppm.sys", "amdppm.sys", "processr.sys"],
            "Gerenciamento de energia (ACPI/processador): use um plano de energia de desempenho durante o jogo e confira se o BIOS está atualizado."),
    ];

    public static string? For(string driver)
    {
        var name = driver.ToLowerInvariant();
        foreach (var (names, advice) in Groups)
            if (names.Any(n => n.EndsWith(".sys", StringComparison.Ordinal) ? name == n.ToLowerInvariant() : name.StartsWith(n.ToLowerInvariant(), StringComparison.Ordinal)))
                return advice;
        return null;
    }
}
