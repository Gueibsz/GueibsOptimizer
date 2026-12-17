using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GueibsOptimizer.Services;

public sealed record MyPcDisk(string Model, string Kind, ulong SizeBytes, string? Health);

public sealed record MyPcMonitor(string DeviceName, int Width, int Height, int CurrentHz, int MaxHz, bool Primary, int? ScalePercent, string? Adapter);

/// <summary>Dados que o Meu PC lê além do resumo da Fase 8. Tudo opcional: o que não deu para ler fica nulo.</summary>
public sealed record MyPcExtras(
    string? FirmwareType,
    bool? SecureBoot,
    string? Tpm,
    string? Architecture,
    int ExtClockMhz,
    (int P, int E)? HybridCores,
    IReadOnlyList<MyPcDisk> Disks,
    IReadOnlyList<MyPcMonitor> Monitors)
{
    public static readonly MyPcExtras Empty = new(null, null, null, null, 0, null, [], []);
}

/// <summary>Fase 15: leituras só de leitura (WMI, registro e funções do Windows). Cada parte falha sozinha.</summary>
public static class MyPcReader
{
    public static Task<MyPcExtras> ReadAsync(IReadOnlyList<MonitorMode> monitors, CancellationToken ct) => Task.Run(() =>
    {
        ct.ThrowIfCancellationRequested();
        var cpu = Safe(() => QueryOne("root\\cimv2", "SELECT ExtClock, Architecture FROM Win32_Processor"), null);
        string? arch = cpu?["Architecture"] is { } a ? ArchitectureText(Convert.ToInt32(a)) : null;
        int ext = cpu?["ExtClock"] is { } e ? Convert.ToInt32(e) : 0;
        ct.ThrowIfCancellationRequested();
        return new MyPcExtras(
            Safe(FirmwareType, null),
            Safe(SecureBoot, null),
            Safe(Tpm, null),
            arch,
            ext,
            Safe(() => MyPcFormat.HybridCores(EfficiencyClasses()), null),
            Safe(Disks, []),
            Safe(() => Monitors(monitors), []));
    }, ct);

    private static T Safe<T>(Func<T> read, T fallback)
    {
        try { return read(); }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or InvalidOperationException
                                       or EntryPointNotFoundException or DllNotFoundException or ArgumentException or FormatException
                                       or InvalidCastException or System.Security.SecurityException)
        { return fallback; }
    }

    private static ManagementBaseObject? QueryOne(string scope, string query)
    {
        using var s = new ManagementObjectSearcher(scope, query);
        return s.Get().Cast<ManagementBaseObject>().FirstOrDefault();
    }

    /// <summary>Win32_Processor.Architecture.</summary>
    public static string? ArchitectureText(int code) => code switch
    {
        0 => "x86",
        5 => "ARM",
        9 => "x64",
        12 => "ARM64",
        _ => null
    };

    /// <summary>MSFT_PhysicalDisk: MediaType 3 = HDD, 4 = SSD; BusType 17 = NVMe, 11 = SATA.</summary>
    public static string DiskKind(int mediaType, int busType) => (mediaType, busType) switch
    {
        (_, 17) => "SSD NVMe",
        (4, 11) => "SSD SATA",
        (4, _) => "SSD",
        (3, _) => "HDD",
        _ => "tipo não informado"
    };

    public static string? HealthText(int? status) => status switch
    {
        0 => "Saudável",
        1 => "Atenção",
        2 => "Não saudável",
        _ => null
    };

    private static IReadOnlyList<MyPcDisk> Disks()
    {
        var list = new List<MyPcDisk>();
        using var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT FriendlyName, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk");
        foreach (ManagementObject mo in s.Get())
            using (mo)
                list.Add(new MyPcDisk((mo["FriendlyName"]?.ToString() ?? string.Empty).Trim(),
                    DiskKind(ToInt(mo["MediaType"]), ToInt(mo["BusType"])),
                    mo["Size"] is { } size ? Convert.ToUInt64(size) : 0,
                    HealthText(mo["HealthStatus"] is { } h ? ToInt(h) : null)));
        return list;
    }

    private static int ToInt(object? v) => v is null ? -1 : Convert.ToInt32(v);

    private static string? Tpm()
    {
        var tpm = QueryOne(@"root\CIMV2\Security\MicrosoftTpm", "SELECT IsEnabled_InitialValue, SpecVersion FROM Win32_Tpm");
        if (tpm is null) return "não encontrado";
        string version = (tpm["SpecVersion"]?.ToString() ?? string.Empty).Split(',')[0].Trim();
        bool enabled = tpm["IsEnabled_InitialValue"] is true;
        if (version.Length == 0) return enabled ? "ativado" : "desativado";
        return enabled ? $"{version} (ativado)" : $"{version} (desativado)";
    }

    private static bool? SecureBoot()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
        return key?.GetValue("UEFISecureBootEnabled") is int v ? v == 1 : null;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFirmwareType(out int firmwareType);

    private static string? FirmwareType() => GetFirmwareType(out int t) ? t switch { 1 => "Legacy (BIOS)", 2 => "UEFI", _ => null } : null;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref int length);

    /// <summary>Classe de eficiência de cada núcleo físico (RelationProcessorCore). Byte 9 de cada registro.</summary>
    private static IReadOnlyCollection<byte> EfficiencyClasses()
    {
        const int relationProcessorCore = 0;
        int len = 0;
        GetLogicalProcessorInformationEx(relationProcessorCore, IntPtr.Zero, ref len);
        if (len <= 0) return [];
        IntPtr buffer = Marshal.AllocHGlobal(len);
        try
        {
            if (!GetLogicalProcessorInformationEx(relationProcessorCore, buffer, ref len)) return [];
            var classes = new List<byte>();
            int offset = 0;
            while (offset + 10 <= len)
            {
                int size = Marshal.ReadInt32(buffer, offset + 4);
                if (size <= 0) break;
                if (Marshal.ReadInt32(buffer, offset) == relationProcessorCore) classes.Add(Marshal.ReadByte(buffer, offset + 9));
                offset += size;
            }
            return classes;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // ---------- Monitores: escala e placa de vídeo ligada a cada um ----------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice dd, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct Pt { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Pt pt, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    /// <summary>DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2. O app é "system aware"; só a thread desta leitura muda, e volta no fim,
    /// senão o Windows devolve a escala do sistema para todos os monitores.</summary>
    private static readonly IntPtr PerMonitorV2 = new(-4);

    private static int? ScaleOf(System.Windows.Forms.Screen screen)
    {
        IntPtr previous = IntPtr.Zero;
        try { previous = SetThreadDpiAwarenessContext(PerMonitorV2); }
        catch (EntryPointNotFoundException) { }
        try
        {
            var center = new Pt { X = screen.Bounds.Left + screen.Bounds.Width / 2, Y = screen.Bounds.Top + screen.Bounds.Height / 2 };
            var hmon = MonitorFromPoint(center, 2);
            if (hmon != IntPtr.Zero && GetDpiForMonitor(hmon, 0, out uint dpi, out _) == 0 && dpi is >= 48 and <= 960)
                return (int)Math.Round(dpi * 100.0 / 96);
            return null;
        }
        finally
        {
            if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
        }
    }

    private static IReadOnlyList<MyPcMonitor> Monitors(IReadOnlyList<MonitorMode> modes)
    {
        var adapters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dd = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
        for (uint i = 0; EnumDisplayDevices(null, i, ref dd, 0); i++)
        {
            if (!string.IsNullOrWhiteSpace(dd.DeviceName)) adapters[dd.DeviceName] = dd.DeviceString?.Trim() ?? string.Empty;
            dd = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
        }
        var screens = System.Windows.Forms.Screen.AllScreens;
        return modes.Select(m =>
        {
            var screen = screens.FirstOrDefault(s => s.DeviceName.Equals(m.DeviceName, StringComparison.OrdinalIgnoreCase));
            int? scale = screen is null ? null : ScaleOf(screen);
            string? adapter = adapters.TryGetValue(m.DeviceName, out var a) && a.Length > 0 ? a : null;
            return new MyPcMonitor(m.DeviceName, m.Width, m.Height, m.CurrentHz, m.MaxHzAtResolution, m.Primary, scale, adapter);
        }).ToList();
    }
}
