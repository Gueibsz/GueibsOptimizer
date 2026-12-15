using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

public interface IDpcMonitor
{
    /// <summary>Mede por <paramref name="seconds"/> segundos. Progresso em segundos passados.</summary>
    Task<DpcReport> MeasureAsync(int seconds, IProgress<int>? progress, CancellationToken ct);
}

/// <summary>
/// Mede DPC/ISR com o rastreamento de eventos do kernel do Windows (ETW), só leitura: abre uma sessão própria de
/// "system logger" (Windows 8 ou mais novo) com os eventos de DPC e de interrupção, lê em tempo real e fecha no fim.
/// Nada é instalado, nenhum driver é carregado e nenhuma configuração muda. A sessão tem nome próprio, então nunca
/// derruba uma sessão de outro programa (LatencyMon, Process Monitor usam a "NT Kernel Logger").
/// </summary>
public sealed class DpcIsrMonitor(Logger logger) : IDpcMonitor
{
    public const string SessionName = "GueibsOptimizer DPC-ISR";

    // Classe PerfInfo do kernel e os tipos de evento de DPC e ISR (documentação "DPC class" e "ISR class" do ETW).
    public static readonly Guid PerfInfoGuid = new("ce1dbfb4-137e-4da6-87b0-3f59aa102cbc");
    public const byte OpThreadedDpc = 66, OpIsr = 67, OpDpc = 68, OpTimerDpc = 69, OpIsrMsi = 50;

    private const uint EVENT_TRACE_FLAG_DPC = 0x00000020;
    private const uint EVENT_TRACE_FLAG_INTERRUPT = 0x00000040;
    private const uint EVENT_TRACE_REAL_TIME_MODE = 0x00000100;
    private const uint EVENT_TRACE_SYSTEM_LOGGER_MODE = 0x02000000;
    private const uint WNODE_FLAG_TRACED_GUID = 0x00020000;
    private const uint PROCESS_TRACE_MODE_REAL_TIME = 0x00000100;
    private const uint PROCESS_TRACE_MODE_RAW_TIMESTAMP = 0x00001000;
    private const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;
    private const uint EVENT_TRACE_CONTROL_QUERY = 0, EVENT_TRACE_CONTROL_STOP = 1;
    private const int ERROR_ALREADY_EXISTS = 183, ERROR_WMI_INSTANCE_NOT_FOUND = 4201;
    private const int NameChars = 1024;

    public async Task<DpcReport> MeasureAsync(int seconds, IProgress<int>? progress, CancellationToken ct)
    {
        seconds = Math.Clamp(seconds, 1, 300);
        var map = new DriverMap(LoadedDrivers());
        var analyzer = new DpcIsrAnalyzer();
        double frequency = Stopwatch.Frequency;
        EventRecordCallback callback = record => OnEvent(record, analyzer, frequency);

        StopOwnSession(); // sobra de uma medição interrompida (app fechado no meio)
        var props = Properties(stop: false);
        ulong session = 0, trace = InvalidTrace;
        Thread? reader = null;
        IntPtr logfilePtr = IntPtr.Zero, loggerName = IntPtr.Zero;
        long lost = 0;
        try
        {
            int err = StartTraceW(out session, SessionName, props);
            if (err == ERROR_ALREADY_EXISTS)
            {
                StopOwnSession();
                Marshal.FreeHGlobal(props);
                props = Properties(stop: false);
                err = StartTraceW(out session, SessionName, props);
            }
            if (err != 0) throw new Win32Exception(err, $"StartTrace: {new Win32Exception(err).Message}");
            logger.Info($"DPC/ISR: sessão de rastreamento do kernel aberta por {seconds} s ({map.Count} drivers carregados).");

            // Estrutura em memória não gerenciada, viva até o CloseTrace.
            loggerName = Marshal.StringToHGlobalUni(SessionName);
            var logfile = new EVENT_TRACE_LOGFILEW
            {
                LoggerName = loggerName,
                ProcessTraceMode = PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD | PROCESS_TRACE_MODE_RAW_TIMESTAMP,
                CurrentEvent = new byte[88],
                LogfileHeader = new byte[280],
                EventRecordCallback = Marshal.GetFunctionPointerForDelegate(callback)
            };
            logfilePtr = Marshal.AllocHGlobal(Marshal.SizeOf<EVENT_TRACE_LOGFILEW>());
            Marshal.StructureToPtr(logfile, logfilePtr, false);
            trace = OpenTraceW(logfilePtr);
            if (trace == InvalidTrace) throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenTrace");

            var handle = trace;
            int processError = 0;
            reader = new Thread(() => processError = ProcessTrace([handle], 1, IntPtr.Zero, IntPtr.Zero))
            { IsBackground = true, Name = "DPC/ISR ETW" };
            reader.Start();

            var sw = Stopwatch.StartNew();
            for (int s = 1; s <= seconds; s++)
            {
                await Task.Delay(TimeSpan.FromSeconds(s) - sw.Elapsed, ct).ConfigureAwait(false);
                progress?.Report(s);
            }
        }
        finally
        {
            lost = StopSession(props);
            Marshal.FreeHGlobal(props);
            if (trace != InvalidTrace)
            {
                reader?.Join(TimeSpan.FromSeconds(5));
                _ = CloseTrace(trace);
            }
            if (logfilePtr != IntPtr.Zero) Marshal.FreeHGlobal(logfilePtr);
            if (loggerName != IntPtr.Zero) Marshal.FreeHGlobal(loggerName);
            GC.KeepAlive(callback);
            logger.Info("DPC/ISR: sessão de rastreamento fechada.");
        }
        ct.ThrowIfCancellationRequested();
        return analyzer.Report(map, seconds, Environment.ProcessorCount, lost);
    }

    /// <summary>A sessão do app ainda existe (usado pelo autoteste para conferir que nada ficou aberto).</summary>
    public static bool SessionExists()
    {
        var props = Properties(stop: true);
        try { return ControlTraceW(0, SessionName, props, EVENT_TRACE_CONTROL_QUERY) == 0; }
        finally { Marshal.FreeHGlobal(props); }
    }

    private static void StopOwnSession()
    {
        var props = Properties(stop: true);
        try { _ = ControlTraceW(0, SessionName, props, EVENT_TRACE_CONTROL_STOP); }
        finally { Marshal.FreeHGlobal(props); }
    }

    private long StopSession(IntPtr props)
    {
        int err = ControlTraceW(0, SessionName, props, EVENT_TRACE_CONTROL_STOP);
        if (err != 0 && err != ERROR_WMI_INSTANCE_NOT_FOUND) logger.Warn($"DPC/ISR: não foi possível fechar a sessão ({err}).");
        return err == 0 ? Marshal.ReadInt32(props, (int)Marshal.OffsetOf<EVENT_TRACE_PROPERTIES>(nameof(EVENT_TRACE_PROPERTIES.EventsLost))) : 0;
    }

    private static void OnEvent(IntPtr record, DpcIsrAnalyzer analyzer, double frequency)
    {
        if (ReadGuid(record, EventRecordLayout.ProviderId) != PerfInfoGuid) return;
        byte opcode = Marshal.ReadByte(record, EventRecordLayout.Opcode);
        bool isr = opcode is OpIsr or OpIsrMsi;
        if (!isr && opcode is not (OpDpc or OpThreadedDpc or OpTimerDpc)) return;
        if (Marshal.ReadInt16(record, EventRecordLayout.UserDataLength) < 16) return;
        var data = Marshal.ReadIntPtr(record, EventRecordLayout.UserData);
        long initial = Marshal.ReadInt64(data, 0);
        ulong routine = (ulong)Marshal.ReadInt64(data, 8);
        long end = Marshal.ReadInt64(record, EventRecordLayout.TimeStamp);
        analyzer.Add(isr, routine, (end - initial) * 1e6 / frequency);
    }

    private static Guid ReadGuid(IntPtr p, int offset)
    {
        Span<byte> b = stackalloc byte[16];
        for (int i = 0; i < 16; i++) b[i] = Marshal.ReadByte(p, offset + i);
        return new Guid(b);
    }

    private static IntPtr Properties(bool stop)
    {
        int size = Marshal.SizeOf<EVENT_TRACE_PROPERTIES>() + NameChars * 2;
        var p = Marshal.AllocHGlobal(size);
        for (int i = 0; i < size; i++) Marshal.WriteByte(p, i, 0);
        var props = new EVENT_TRACE_PROPERTIES
        {
            Wnode = new WNODE_HEADER
            {
                BufferSize = (uint)size,
                Flags = WNODE_FLAG_TRACED_GUID,
                ClientContext = 1, // relógio QPC: o mesmo do InitialTime dos eventos
                Guid = stop ? Guid.Empty : Guid.NewGuid()
            },
            BufferSize = 256,
            MinimumBuffers = 32,
            MaximumBuffers = 128,
            FlushTimer = 1,
            LogFileMode = stop ? 0 : EVENT_TRACE_REAL_TIME_MODE | EVENT_TRACE_SYSTEM_LOGGER_MODE,
            EnableFlags = stop ? 0 : EVENT_TRACE_FLAG_DPC | EVENT_TRACE_FLAG_INTERRUPT,
            LoggerNameOffset = (uint)Marshal.SizeOf<EVENT_TRACE_PROPERTIES>()
        };
        Marshal.StructureToPtr(props, p, false);
        return p;
    }

    /// <summary>Drivers carregados no kernel (endereço e nome), pela API do Windows. Precisa de administrador.</summary>
    public static List<KernelModule> LoadedDrivers()
    {
        var result = new List<KernelModule>();
        if (!EnumDeviceDrivers(null, 0, out uint needed) || needed == 0) return result;
        var bases = new IntPtr[needed / IntPtr.Size + 16];
        if (!EnumDeviceDrivers(bases, (uint)(bases.Length * IntPtr.Size), out needed)) return result;
        var name = new StringBuilder(260);
        foreach (var b in bases.Take((int)(needed / IntPtr.Size)))
        {
            if (b == IntPtr.Zero) continue;
            name.Clear();
            if (GetDeviceDriverBaseNameW(b, name, (uint)name.Capacity) > 0) result.Add(new KernelModule((ulong)b, name.ToString()));
        }
        return result;
    }

    // --- Interop (advapi32/psapi). Tamanhos conferidos em teste: 120, 448 e 112 bytes no x64. ---

    internal static readonly ulong InvalidTrace = ulong.MaxValue;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void EventRecordCallback(IntPtr eventRecord);

    [StructLayout(LayoutKind.Sequential)]
    internal struct WNODE_HEADER
    {
        public uint BufferSize;
        public uint ProviderId;
        public ulong HistoricalContext;
        public long TimeStamp;
        public Guid Guid;
        public uint ClientContext;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct EVENT_TRACE_PROPERTIES
    {
        public WNODE_HEADER Wnode;
        public uint BufferSize, MinimumBuffers, MaximumBuffers, MaximumFileSize, LogFileMode, FlushTimer, EnableFlags;
        public int AgeLimit;
        public uint NumberOfBuffers, FreeBuffers, EventsLost, BuffersWritten, LogBuffersLost, RealTimeBuffersLost;
        public IntPtr LoggerThreadId;
        public uint LogFileNameOffset, LoggerNameOffset;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct EVENT_TRACE_LOGFILEW
    {
        public IntPtr LogFileName;
        public IntPtr LoggerName;
        public long CurrentTime;
        public uint BuffersRead;
        public uint ProcessTraceMode;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 88)] public byte[] CurrentEvent;   // EVENT_TRACE
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 280)] public byte[] LogfileHeader; // TRACE_LOGFILE_HEADER
        public IntPtr BufferCallback;
        public uint BufferSize;
        public uint Filled;
        public uint EventsLost;
        public IntPtr EventRecordCallback;
        public uint IsKernelTrace;
        public IntPtr Context;
    }

    /// <summary>Posições dentro de EVENT_RECORD (x64): EVENT_HEADER de 80 bytes, depois o contexto do buffer.</summary>
    internal static class EventRecordLayout
    {
        public const int TimeStamp = 16, ProviderId = 24, Opcode = 45, UserDataLength = 86, UserData = 96, Size = 112;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int StartTraceW(out ulong sessionHandle, string sessionName, IntPtr properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int ControlTraceW(ulong sessionHandle, string sessionName, IntPtr properties, uint controlCode);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ulong OpenTraceW(IntPtr logfile);

    [DllImport("advapi32.dll")]
    private static extern int ProcessTrace(ulong[] handleArray, uint handleCount, IntPtr startTime, IntPtr endTime);

    [DllImport("advapi32.dll")]
    private static extern int CloseTrace(ulong traceHandle);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EnumDeviceDrivers([Out] IntPtr[]? imageBases, uint cb, out uint needed);

    [DllImport("psapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetDeviceDriverBaseNameW(IntPtr imageBase, StringBuilder baseName, uint size);
}
