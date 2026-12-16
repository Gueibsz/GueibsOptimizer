using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

public enum DiskKindDetected { Unknown, Hdd, Ssd }

/// <summary>Uma amostra do disco C: (contadores do Windows).</summary>
public sealed record DiskSample(double BusyPercent, double QueueLength);

/// <summary>Bytes lidos e gravados por um processo durante a medição, e o serviço do Windows que ele hospeda (se houver).</summary>
public sealed record ProcessIo(string Name, int Pid, ulong Bytes, string? Service);

public enum DiskCulprit { None, SysMain, SearchIndexer, Antimalware, WindowsUpdate }

public sealed record DiskDiagnosisResult(
    DiskKindDetected Kind, double BusyAverage, double QueueAverage, bool IsBusy,
    IReadOnlyList<ProcessIo> Top, DiskCulprit Culprit, IReadOnlyList<string> Lines);

/// <summary>
/// 13.3: "Diagnóstico de disco", somente leitura. Lógica pura (testada): média de uso e fila, os processos que mais
/// usaram o disco e o culpado conhecido (SysMain, indexador, antimalware, Windows Update), com a orientação certa.
/// Nada é alterado; a ação sugerida fica a cargo da pessoa.
/// </summary>
public static class DiskDiagnosis
{
    /// <summary>Acima disso (média de % de tempo ocupado) o disco é considerado sobrecarregado.</summary>
    public const double BusyThreshold = 50;

    /// <summary>Parte mínima do total de E/S para apontar um culpado.</summary>
    public const double CulpritShare = 0.30;

    private static readonly string[] IndexerProcesses = ["SearchIndexer", "SearchProtocolHost", "SearchFilterHost"];
    private static readonly string[] AntimalwareProcesses = ["MsMpEng", "MpDefenderCoreService", "NisSrv", "MpCmdRun"];

    public static DiskCulprit CulpritOf(ProcessIo p)
    {
        if (p.Service is { } s)
        {
            if (s.Equals("SysMain", StringComparison.OrdinalIgnoreCase)) return DiskCulprit.SysMain;
            if (s.Equals("WSearch", StringComparison.OrdinalIgnoreCase)) return DiskCulprit.SearchIndexer;
            if (s.Equals("wuauserv", StringComparison.OrdinalIgnoreCase) || s.Equals("DoSvc", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("UsoSvc", StringComparison.OrdinalIgnoreCase) || s.Equals("TrustedInstaller", StringComparison.OrdinalIgnoreCase))
                return DiskCulprit.WindowsUpdate;
            if (s.Equals("WinDefend", StringComparison.OrdinalIgnoreCase)) return DiskCulprit.Antimalware;
        }
        if (IndexerProcesses.Contains(p.Name, StringComparer.OrdinalIgnoreCase)) return DiskCulprit.SearchIndexer;
        if (AntimalwareProcesses.Contains(p.Name, StringComparer.OrdinalIgnoreCase)) return DiskCulprit.Antimalware;
        if (p.Name.Equals("TiWorker", StringComparison.OrdinalIgnoreCase)) return DiskCulprit.WindowsUpdate;
        return DiskCulprit.None;
    }

    public static DiskDiagnosisResult Analyze(IReadOnlyList<DiskSample> samples, IReadOnlyList<ProcessIo> io, DiskKindDetected kind)
    {
        // Número lido de fora: só valores finitos, limitados ao intervalo válido (BUG-028).
        var valid = samples.Where(s => double.IsFinite(s.BusyPercent) && double.IsFinite(s.QueueLength)).ToList();
        double busy = valid.Count == 0 ? 0 : valid.Average(s => Math.Clamp(s.BusyPercent, 0, 100));
        double queue = valid.Count == 0 ? 0 : valid.Average(s => Math.Clamp(s.QueueLength, 0, 10_000));
        bool isBusy = busy >= BusyThreshold;

        var top = io.Where(p => p.Bytes > 0).OrderByDescending(p => p.Bytes).Take(5).ToList();
        ulong total = io.Aggregate(0UL, (a, p) => a + p.Bytes);
        var culprit = DiskCulprit.None;
        if (isBusy && total > 0)
        {
            // Soma por culpado (o indexador usa vários processos).
            var byCulprit = io.GroupBy(CulpritOf).Where(g => g.Key != DiskCulprit.None)
                .Select(g => (g.Key, Bytes: g.Aggregate(0UL, (a, p) => a + p.Bytes))).OrderByDescending(x => x.Bytes).ToList();
            if (byCulprit.Count > 0 && byCulprit[0].Bytes >= total * CulpritShare) culprit = byCulprit[0].Key;
        }

        var lines = new List<string>
        {
            kind switch
            {
                DiskKindDetected.Ssd => "Disco C: SSD.",
                DiskKindDetected.Hdd => "Disco C: HD (disco rígido).",
                _ => "Disco C: tipo não identificado."
            },
            $"Uso médio do disco: {busy:0}% · fila média: {queue:0.0}."
        };
        lines.Add(isBusy ? "O disco ficou ocupado a maior parte do tempo." : "O disco não ficou sobrecarregado durante a medição.");
        lines.Add(culprit switch
        {
            DiskCulprit.SysMain when kind == DiskKindDetected.Hdd =>
                "O SysMain (pré-carregamento de apps) foi quem mais usou o disco. Em HD, desligá-lo costuma ajudar mais: veja o ajuste \"Desligar o SysMain\" no nível Extremo.",
            DiskCulprit.SysMain when kind == DiskKindDetected.Unknown =>
                "O SysMain (pré-carregamento de apps) foi quem mais usou o disco. Em HD, desligá-lo costuma ajudar mais; em SSD o ganho costuma ser pequeno.",
            DiskCulprit.SysMain =>
                "O SysMain (pré-carregamento de apps) foi quem mais usou o disco. Em SSD o ganho de desligá-lo costuma ser pequeno; se o uso alto for raro, deixe como está.",
            DiskCulprit.SearchIndexer => "O indexador do Windows Search foi quem mais usou o disco. Ele termina sozinho; se acontecer sempre, mude a busca de \"Avançado\" para \"Clássico\" em Configurações > Privacidade e segurança > Pesquisando no Windows.",
            DiskCulprit.Antimalware => "O antivírus estava verificando arquivos. Não desligue a proteção: espere a verificação terminar.",
            DiskCulprit.WindowsUpdate => "O Windows Update estava baixando ou instalando atualizações. Espere terminar.",
            _ when isBusy => "Nenhum culpado conhecido. Veja abaixo os programas que mais usaram o disco.",
            _ => "Nada a fazer."
        });
        if (isBusy && culprit is DiskCulprit.SysMain or DiskCulprit.SearchIndexer)
            lines.Add(kind == DiskKindDetected.Ssd ? "SSD: o ganho costuma ser pequeno." : kind == DiskKindDetected.Hdd ? "HD: costuma ajudar mais." : string.Empty);
        return new DiskDiagnosisResult(kind, busy, queue, isBusy, top, culprit, lines.Where(l => l.Length > 0).ToList());
    }
}

/// <summary>Leituras reais (só leitura): contadores do disco C:, E/S por processo e tipo do disco.</summary>
public sealed class DiskDiagnosticsReader(Logger logger)
{
    public async Task<DiskDiagnosisResult> MeasureAsync(TimeSpan duration, CancellationToken ct = default)
    {
        var kind = ReadKind();
        var before = ReadProcessIo();
        var samples = new List<DiskSample>();
        var end = DateTime.UtcNow + duration;
        while (DateTime.UtcNow < end)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            if (ReadSample() is { } s) samples.Add(s);
        }
        var after = ReadProcessIo();
        var services = ReadServicePids();
        var io = after.Select(a =>
        {
            ulong prev = before.TryGetValue(a.Key, out var b) && b.Name == a.Value.Name ? b.Bytes : 0;
            ulong delta = a.Value.Bytes >= prev ? a.Value.Bytes - prev : 0;
            return new ProcessIo(a.Value.Name, a.Key, delta, services.GetValueOrDefault(a.Key));
        }).ToList();
        return DiskDiagnosis.Analyze(samples, io, kind);
    }

    private DiskSample? ReadSample()
    {
        try
        {
            using var s = new ManagementObjectSearcher(
                "SELECT PercentIdleTime, CurrentDiskQueueLength FROM Win32_PerfFormattedData_PerfDisk_LogicalDisk WHERE Name = 'C:'");
            foreach (ManagementObject mo in s.Get())
                using (mo)
                {
                    double idle = Convert.ToDouble(mo["PercentIdleTime"] ?? 100);
                    double queue = Convert.ToDouble(mo["CurrentDiskQueueLength"] ?? 0);
                    return new DiskSample(100 - Math.Clamp(idle, 0, 100), queue);
                }
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { logger.Warn($"Contador do disco: {ex.Message}"); }
        return null;
    }

    /// <summary>Tipo do disco que tem o C: (MSFT_Partition → MSFT_PhysicalDisk.MediaType: 3 = HD, 4 = SSD).</summary>
    private DiskKindDetected ReadKind()
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            string? disk = null;
            using (var p = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter = 'C'")))
                foreach (ManagementObject mo in p.Get()) using (mo) disk ??= mo["DiskNumber"]?.ToString();
            if (disk is null) return DiskKindDetected.Unknown;
            using var d = new ManagementObjectSearcher(scope, new ObjectQuery($"SELECT DeviceId, MediaType FROM MSFT_PhysicalDisk"));
            foreach (ManagementObject mo in d.Get())
                using (mo)
                    if (mo["DeviceId"]?.ToString() == disk)
                        return Convert.ToInt32(mo["MediaType"] ?? 0) switch { 3 => DiskKindDetected.Hdd, 4 => DiskKindDetected.Ssd, _ => DiskKindDetected.Unknown };
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { logger.Warn($"Tipo do disco: {ex.Message}"); }
        return DiskKindDetected.Unknown;
    }

    private static Dictionary<int, (string Name, ulong Bytes)> ReadProcessIo()
    {
        var map = new Dictionary<int, (string, ulong)>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                IntPtr h = OpenProcess(ProcessQueryLimitedInformation, false, p.Id);
                if (h == IntPtr.Zero) continue;
                try
                {
                    if (GetProcessIoCounters(h, out var c)) map[p.Id] = (p.ProcessName, c.ReadTransferCount + c.WriteTransferCount);
                }
                finally { CloseHandle(h); }
            }
        }
        return map;
    }

    /// <summary>PID → serviço, só para os serviços que interessam ao diagnóstico.</summary>
    private Dictionary<int, string> ReadServicePids()
    {
        var map = new Dictionary<int, string>();
        try
        {
            using var s = new ManagementObjectSearcher(
                "SELECT Name, ProcessId FROM Win32_Service WHERE ProcessId > 0 AND (Name = 'SysMain' OR Name = 'WSearch' OR Name = 'wuauserv' OR Name = 'DoSvc' OR Name = 'UsoSvc' OR Name = 'TrustedInstaller' OR Name = 'WinDefend')");
            foreach (ManagementObject mo in s.Get())
                using (mo) map.TryAdd(Convert.ToInt32(mo["ProcessId"]), mo["Name"]?.ToString() ?? string.Empty);
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException) { logger.Warn($"Serviços: {ex.Message}"); }
        return map;
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
