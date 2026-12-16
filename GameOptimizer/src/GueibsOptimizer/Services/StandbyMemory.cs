using System.ComponentModel;
using System.Management;
using System.Runtime.InteropServices;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

/// <summary>Memória livre (listas Free e Zero), em espera (Standby, o cache de arquivos) e total, em bytes.</summary>
public sealed record MemoryLists(ulong FreeBytes, ulong StandbyBytes, ulong TotalBytes);

/// <summary>
/// Memória em espera (3.5). Regra de quando limpar: lista em espera de pelo menos 1 GB e memória livre abaixo de 1 GB,
/// no máximo uma vez a cada 60 s. Mesmo critério padrão do ISLC (Intelligent Standby List Cleaner).
/// </summary>
public sealed class StandbyCleaner(Logger logger, bool dryRun)
{
    public const ulong StandbyAtLeast = 1024UL * 1024 * 1024;
    public const ulong FreeBelow = 1024UL * 1024 * 1024;
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);

    private DateTime _last = DateTime.MinValue;

    public int Purges { get; private set; }

    /// <summary>A regra, separada para os testes. Números fora do normal nunca disparam a limpeza (BUG-028).</summary>
    public static bool ShouldPurge(MemoryLists m) =>
        m.TotalBytes > 0 && m.FreeBytes <= m.TotalBytes && m.StandbyBytes <= m.TotalBytes &&
        m.StandbyBytes >= StandbyAtLeast && m.FreeBytes < FreeBelow;

    /// <summary>Uma verificação. True quando limpou (ou, em simulação, quando limparia).</summary>
    public bool Tick(DateTime nowUtc, Func<MemoryLists?> read, Func<bool> purge)
    {
        if (nowUtc - _last < Cooldown) return false;
        if (read() is not { } m || !ShouldPurge(m)) return false;
        _last = nowUtc;
        string mb(ulong b) => $"{b / (1024 * 1024)} MB";
        if (dryRun)
        {
            logger.Simulated($"Modo Jogo: a memória em espera seria limpa ({mb(m.StandbyBytes)} em espera, {mb(m.FreeBytes)} livres)");
            Purges++;
            return true;
        }
        if (!purge())
        {
            logger.Warn("Modo Jogo: o Windows recusou limpar a memória em espera.");
            return false;
        }
        Purges++;
        logger.Info($"Modo Jogo: memória em espera limpa ({mb(m.StandbyBytes)} em espera, {mb(m.FreeBytes)} livres antes).");
        return true;
    }
}

/// <summary>Leitura pelos contadores de desempenho do Windows (WMI) e limpeza pela mesma chamada do RAMMap.</summary>
/// <summary>Resultado do botão manual (13.14): listas medidas antes e depois.</summary>
public sealed record StandbyPurgeResult(bool Simulated, bool Success, MemoryLists? Before, MemoryLists? After);

/// <summary>
/// 13.14: "Limpar lista de espera" manual. Uma vez por clique, nunca em loop. A chamada usada
/// (NtSetSystemInformation, SystemMemoryListInformation) não é documentada pela Microsoft; está dito na ajuda.
/// </summary>
public static class ManualStandbyPurge
{
    public static StandbyPurgeResult Run(Func<MemoryLists?> read, Func<bool> purge, bool dryRun, Logger logger)
    {
        var before = read();
        if (dryRun)
        {
            logger.Simulated("Esvaziar a lista de memória em espera (uma vez)");
            return new StandbyPurgeResult(true, true, before, before);
        }
        bool ok = purge();
        logger.Info(ok ? "Lista de memória em espera esvaziada (manual)." : "Não foi possível esvaziar a lista de memória em espera.");
        return new StandbyPurgeResult(false, ok, before, ok ? read() : before);
    }

    private static string Gb(ulong b) => $"{b / (1024d * 1024 * 1024):0.0} GB";

    public static string Describe(StandbyPurgeResult r)
    {
        if (r.Simulated) return "Simulação: a lista em espera seria esvaziada uma vez.";
        if (!r.Success) return "Não foi possível esvaziar a lista em espera (precisa do app aberto como administrador).";
        if (r.Before is not { } b || r.After is not { } a) return "Lista em espera esvaziada. Não foi possível medir antes e depois.";
        return $"Em espera: {Gb(b.StandbyBytes)} → {Gb(a.StandbyBytes)} · livre: {Gb(b.FreeBytes)} → {Gb(a.FreeBytes)} (medido). O Windows volta a encher essa lista com o uso; é normal.";
    }
}

public static class StandbyMemoryNative
{
    /// <summary>Contadores documentados "Memória": Free &amp; Zero Page List Bytes e Standby Cache (Core, Normal, Reserve).</summary>
    public static MemoryLists? Read()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT FreeAndZeroPageListBytes, StandbyCacheCoreBytes, StandbyCacheNormalPriorityBytes, StandbyCacheReserveBytes FROM Win32_PerfRawData_PerfOS_Memory");
            foreach (ManagementObject o in searcher.Get())
            {
                ulong U(string n) => Convert.ToUInt64(o[n] ?? 0UL);
                var (_, total) = MemoryCleanerService.ReadMemory();
                return new MemoryLists(U("FreeAndZeroPageListBytes"),
                    U("StandbyCacheCoreBytes") + U("StandbyCacheNormalPriorityBytes") + U("StandbyCacheReserveBytes"), total);
            }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or InvalidCastException or OverflowException) { }
        return null;
    }

    private const int SystemMemoryListInformation = 80;
    private const int MemoryPurgeStandbyList = 4;

    /// <summary>Esvazia a lista em espera (o Windows recarrega do disco o que precisar). Precisa de administrador.</summary>
    public static bool Purge()
    {
        if (!EnablePrivilege("SeProfileSingleProcessPrivilege")) return false;
        int command = MemoryPurgeStandbyList;
        return NtSetSystemInformation(SystemMemoryListInformation, ref command, sizeof(int)) == 0;
    }

    private static bool EnablePrivilege(string name)
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x0020 | 0x0008, out var token)) return false; // ADJUST_PRIVILEGES | QUERY
        try
        {
            if (!LookupPrivilegeValueW(null, name, out long luid)) return false;
            var tp = new TOKEN_PRIVILEGES { PrivilegeCount = 1, Luid = luid, Attributes = 0x00000002 }; // SE_PRIVILEGE_ENABLED
            return AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero) && Marshal.GetLastWin32Error() == 0;
        }
        finally { CloseHandle(token); }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TOKEN_PRIVILEGES
    {
        public int PrivilegeCount;
        public long Luid;
        public int Attributes;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int infoClass, ref int info, int length);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LookupPrivilegeValueW(string? system, string name, out long luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES state, int length, IntPtr previous, IntPtr returnLength);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
