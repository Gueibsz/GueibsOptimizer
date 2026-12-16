using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace GueibsOptimizer.Core;

/// <summary>
/// Abre um programa SEM administrador a partir do app (que roda elevado). Usado para reabrir o Explorer (BUG-044):
/// aberto direto pelo app, ele herdava a elevação, e tudo o que a pessoa abrisse pela barra de tarefas rodaria como admin.
/// Usa o token de um processo da mesma pessoa, da mesma sessão e sem elevação (sihost, ctfmon...), como o próprio Windows faz.
/// </summary>
public static class UnelevatedLauncher
{
    /// <summary>Processos da sessão do usuário que sempre rodam sem elevação.</summary>
    private static readonly string[] Donors = ["sihost", "ctfmon", "taskhostw", "RuntimeBroker", "StartMenuExperienceHost", "ShellExperienceHost", "TextInputHost"];

    /// <summary>Diz se o processo roda elevado; null quando não dá para ler.</summary>
    public static bool? IsElevated(int pid)
    {
        IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            if (!OpenProcessToken(process, TokenQuery, out var token)) return null;
            try { return GetTokenInformation(token, TokenElevation, out int elevated, sizeof(int), out _) ? elevated != 0 : null; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    /// <summary>
    /// O app roda elevado com o UAC ligado (TokenElevationTypeFull): a mesma conta tem uma versão sem administrador.
    /// Falso com o UAC desligado ou com o app sem elevação: nesses casos abrir direto já é o normal da conta.
    /// </summary>
    public static bool HasUnelevatedToken()
    {
        using var me = WindowsIdentity.GetCurrent();
        return GetTokenInformation(me.Token, TokenElevationTypeClass, out int type, sizeof(int), out _) && type == TokenElevationTypeFull;
    }

    /// <summary>Inicia <paramref name="path"/> sem elevação. Retorna o PID, ou null se nenhum processo doador serviu.</summary>
    public static int? Start(string path, Action<string>? log = null) => Start(path, null, log);

    /// <summary>Igual, com argumentos (ex.: explorer.exe com um link, que abre o navegador padrão sem elevação).</summary>
    public static int? Start(string path, string? arguments, Action<string>? log)
    {
        var me = WindowsIdentity.GetCurrent().User;
        int session = Process.GetCurrentProcess().SessionId;
        foreach (var name in Donors)
        {
            var list = Process.GetProcessesByName(name);
            try
            {
                foreach (var p in list)
                {
                    if (p.SessionId != session || IsElevated(p.Id) != false) continue;
                    if (TryStartWithTokenOf(p.Id, me, path, arguments, log) is { } pid) return pid;
                }
            }
            finally { foreach (var p in list) p.Dispose(); }
        }
        log?.Invoke("Nenhum processo sem elevação da mesma pessoa e sessão serviu para abrir o programa.");
        return null;
    }

    private static int? TryStartWithTokenOf(int donorPid, SecurityIdentifier? me, string path, string? arguments, Action<string>? log)
    {
        IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, donorPid);
        if (process == IntPtr.Zero) { log?.Invoke($"OpenProcess({donorPid}): erro {Marshal.GetLastWin32Error()}"); return null; }
        IntPtr token = IntPtr.Zero, primary = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(process, TokenQuery | TokenDuplicate | TokenAssignPrimary, out token)) { log?.Invoke($"OpenProcessToken({donorPid}): erro {Marshal.GetLastWin32Error()}"); return null; }
            // Só o token da mesma pessoa: nunca abre o programa em nome de outra conta.
            using (var id = new WindowsIdentity(token))
                if (me is null || id.User != me) { log?.Invoke($"Processo {donorPid} é de outra conta."); return null; }
            if (!DuplicateTokenEx(token, MaximumAllowed, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out primary)) { log?.Invoke($"DuplicateTokenEx({donorPid}): erro {Marshal.GetLastWin32Error()}"); return null; }
            var si = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
            if (!CreateProcessWithTokenW(primary, 0, path, arguments is null ? null : $"\"{path}\" {arguments}", CreateUnicodeEnvironment, IntPtr.Zero,
                    System.IO.Path.GetDirectoryName(path), ref si, out var pi)) { log?.Invoke($"CreateProcessWithTokenW({donorPid}): erro {Marshal.GetLastWin32Error()}"); return null; }
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            return pi.dwProcessId;
        }
        finally
        {
            if (primary != IntPtr.Zero) CloseHandle(primary);
            if (token != IntPtr.Zero) CloseHandle(token);
            CloseHandle(process);
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000, TokenAssignPrimary = 0x0001, TokenDuplicate = 0x0002, TokenQuery = 0x0008;
    private const uint MaximumAllowed = 0x02000000, CreateUnicodeEnvironment = 0x00000400;
    private const int TokenElevationTypeClass = 18, TokenElevationTypeFull = 2, TokenElevation = 20, SecurityImpersonation = 2, TokenPrimary = 1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int length, out int returned);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(IntPtr existing, uint access, IntPtr attributes, int level, int type, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string? application, string? commandLine, uint creationFlags,
        IntPtr environment, string? currentDirectory, ref StartupInfo startupInfo, out ProcessInformation processInfo);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
