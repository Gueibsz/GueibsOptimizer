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
        var started = StartWithDonor(path, arguments is null ? null : $"\"{path}\" {arguments}", System.IO.Path.GetDirectoryName(path),
            CreateUnicodeEnvironment, keepProcessHandle: false, log);
        return started?.Pid;
    }

    /// <summary>
    /// Roda um programa de console SEM elevação, sem janela, e espera o fim (BUG-061: instaladores que recusam
    /// administrador, como o do Spotify pelo winget). Os argumentos são citados um a um pelas regras do Windows
    /// (<see cref="CommandLine"/>), nunca concatenados crus. Devolve o código de saída, ou null se não deu para iniciar
    /// sem elevação ou se passou do tempo (o processo é encerrado). Cancelar encerra o processo e lança.
    /// </summary>
    public static Task<int?> RunAndWaitAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout,
        CancellationToken ct, Action<string>? log = null) =>
        Task.Run(() => RunAndWait(fileName, arguments, timeout, ct, log), ct);

    private static int? RunAndWait(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct, Action<string>? log)
    {
        var started = StartWithDonor(null, CommandLine(fileName, arguments), null, CreateUnicodeEnvironment | CreateNoWindow, keepProcessHandle: true, log);
        if (started is not { } s) return null;
        try
        {
            var deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                uint wait = WaitForSingleObject(s.Process, 500);
                if (wait == WaitObject0) break;
                if (wait != WaitTimeout) { log?.Invoke($"WaitForSingleObject: erro {Marshal.GetLastWin32Error()}"); return null; }
                if (ct.IsCancellationRequested)
                {
                    TerminateProcess(s.Process, 1);
                    ct.ThrowIfCancellationRequested();
                }
                if (DateTime.UtcNow > deadline)
                {
                    TerminateProcess(s.Process, 1);
                    log?.Invoke($"{fileName} sem administrador passou do tempo e foi encerrado.");
                    return null;
                }
            }
            return GetExitCodeProcess(s.Process, out uint code) ? unchecked((int)code) : null;
        }
        finally { CloseHandle(s.Process); }
    }

    /// <summary>Linha de comando com cada argumento citado pelas regras do Windows (CommandLineToArgvW devolve os mesmos).</summary>
    public static string CommandLine(string fileName, IEnumerable<string> arguments) =>
        string.Join(' ', new[] { QuoteArgument(fileName) }.Concat(arguments.Select(QuoteArgument)));

    /// <summary>Cita um argumento: aspas só quando precisa; barras antes de aspas são dobradas e a aspa vira \".</summary>
    public static string QuoteArgument(string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0) return argument;
        var sb = new System.Text.StringBuilder(argument.Length + 2).Append('"');
        int backslashes = 0;
        foreach (char c in argument)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"') sb.Append('\\', backslashes * 2 + 1);
            else sb.Append('\\', backslashes);
            sb.Append(c);
            backslashes = 0;
        }
        return sb.Append('\\', backslashes * 2).Append('"').ToString();
    }

    private static (int Pid, IntPtr Process)? StartWithDonor(string? application, string? commandLine, string? currentDirectory, uint flags,
        bool keepProcessHandle, Action<string>? log)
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
                    if (TryStartWithTokenOf(p.Id, me, application, commandLine, currentDirectory, flags, keepProcessHandle, log) is { } started) return started;
                }
            }
            finally { foreach (var p in list) p.Dispose(); }
        }
        log?.Invoke("Nenhum processo sem elevação da mesma pessoa e sessão serviu para abrir o programa.");
        return null;
    }

    private static (int Pid, IntPtr Process)? TryStartWithTokenOf(int donorPid, SecurityIdentifier? me, string? application, string? commandLine,
        string? currentDirectory, uint flags, bool keepProcessHandle, Action<string>? log)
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
            if (!CreateProcessWithTokenW(primary, 0, application, commandLine, flags, IntPtr.Zero,
                    string.IsNullOrEmpty(currentDirectory) ? null : currentDirectory, ref si, out var pi)) { log?.Invoke($"CreateProcessWithTokenW({donorPid}): erro {Marshal.GetLastWin32Error()}"); return null; }
            CloseHandle(pi.hThread);
            if (keepProcessHandle) return (pi.dwProcessId, pi.hProcess);
            CloseHandle(pi.hProcess);
            return (pi.dwProcessId, IntPtr.Zero);
        }
        finally
        {
            if (primary != IntPtr.Zero) CloseHandle(primary);
            if (token != IntPtr.Zero) CloseHandle(token);
            CloseHandle(process);
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000, TokenAssignPrimary = 0x0001, TokenDuplicate = 0x0002, TokenQuery = 0x0008;
    private const uint MaximumAllowed = 0x02000000, CreateUnicodeEnvironment = 0x00000400, CreateNoWindow = 0x08000000;
    private const uint WaitObject0 = 0, WaitTimeout = 0x102;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);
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
