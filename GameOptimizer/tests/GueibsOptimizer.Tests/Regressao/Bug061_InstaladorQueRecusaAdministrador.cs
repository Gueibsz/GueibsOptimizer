using System.Runtime.InteropServices;
using System.Text;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-061: instalar o Spotify pelo Instalar Apps falhava com "O instalador terminou com o código 0x8A150056". O código
/// é APPINSTALLER_CLI_ERROR_INSTALLER_PROHIBITS_ELEVATION: o instalador recusa administrador, e o app (e o winget que ele
/// abre) roda sempre elevado. Agora o mesmo comando é repetido sem elevação, com o token da própria conta; sem essa
/// via (UAC desligado), a mensagem explica o motivo. Nada aqui roda o winget de verdade.
/// </summary>
public sealed class Bug061_InstaladorQueRecusaAdministrador
{
    private const int Prohibits = unchecked((int)0x8A150056);

    [Fact]
    public async Task RecusaAdministrador_TentaDeNovoSemAdministrador_EInstala()
    {
        var unelevated = new List<IReadOnlyList<string>>();
        var svc = Service(Prohibits, hasUnelevated: true, (args, _, _) => { unelevated.Add(args); return Task.FromResult<int?>(0); });

        var result = await svc.InstallAsync("Spotify.Spotify");

        Assert.Equal(InstallOutcome.Installed, result.Outcome);
        var args = Assert.Single(unelevated);
        Assert.Equal(["install", "--id", "Spotify.Spotify", "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"], args);
    }

    [Fact]
    public async Task UacDesligado_NaoTentaEExplica()
    {
        int calls = 0;
        var svc = Service(Prohibits, hasUnelevated: false, (_, _, _) => { calls++; return Task.FromResult<int?>(0); });

        var result = await svc.InstallAsync("Spotify.Spotify");

        Assert.Equal(InstallOutcome.Failed, result.Outcome);
        Assert.Equal(WingetService.MsgNeedsNoAdmin, result.Message);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task SemAdministradorNaoIniciou_Explica()
    {
        var svc = Service(Prohibits, hasUnelevated: true, (_, _, _) => Task.FromResult<int?>(null));

        var result = await svc.InstallAsync("Spotify.Spotify");

        Assert.Equal(InstallOutcome.Failed, result.Outcome);
        Assert.Equal(WingetService.MsgNeedsNoAdmin, result.Message);
        Assert.DoesNotContain("0x8A150056", result.Message);
    }

    [Fact]
    public async Task OutroErro_NaoTentaSemAdministrador()
    {
        int calls = 0;
        var svc = Service(unchecked((int)0x8A150014), hasUnelevated: true, (_, _, _) => { calls++; return Task.FromResult<int?>(0); });

        Assert.Equal(InstallOutcome.Failed, (await svc.InstallAsync("Spotify.Spotify")).Outcome);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task AtualizarTambemTentaSemAdministrador()
    {
        var unelevated = new List<IReadOnlyList<string>>();
        var svc = Service(Prohibits, hasUnelevated: true, (args, _, _) => { unelevated.Add(args); return Task.FromResult<int?>(0); });

        var result = await svc.UpgradeAsync("Spotify.Spotify");

        Assert.Equal(InstallOutcome.Updated, result.Outcome);
        Assert.Equal("upgrade", Assert.Single(unelevated)[0]);
    }

    [Fact]
    public async Task Simulacao_NaoRodaNada()
    {
        int calls = 0;
        var logger = new Logger(null);
        var svc = new WingetService(new Shell(logger, dryRun: true, new Runner(Prohibits)), logger)
        {
            HasUnelevatedToken = () => true,
            RunUnelevated = (_, _, _) => { calls++; return Task.FromResult<int?>(0); }
        };

        Assert.Equal(InstallOutcome.Simulated, (await svc.InstallAsync("Spotify.Spotify")).Outcome);
        Assert.Equal(0, calls);
    }

    /// <summary>A linha de comando sem elevação devolve os mesmos argumentos quando o Windows a separa.</summary>
    [Fact]
    public void LinhaDeComandoVoltaComOsMesmosArgumentos()
    {
        string[] args = ["install", "--id", "Spotify.Spotify", "com espaço", "aspas\"no meio", @"C:\pasta com espaço\", @"barra\\", "", "tab\tdentro"];
        string line = UnelevatedLauncher.CommandLine(@"C:\Users\x\AppData\Local\Microsoft\WindowsApps\winget.exe", args);

        Assert.Equal(args, SplitLikeWindows(line).Skip(1));
    }

    private static WingetService Service(int elevatedExitCode, bool hasUnelevated, Func<IReadOnlyList<string>, TimeSpan, CancellationToken, Task<int?>> runUnelevated)
    {
        var logger = new Logger(null);
        return new WingetService(new Shell(logger, dryRun: false, new Runner(elevatedExitCode)), logger)
        {
            HasUnelevatedToken = () => hasUnelevated,
            RunUnelevated = runUnelevated
        };
    }

    /// <summary>winget.exe falso, elevado: responde sempre o mesmo código.</summary>
    private sealed class Runner(int exitCode) : IProcessRunner
    {
        public Task<ShellResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, Encoding? outputEncoding, CancellationToken ct) =>
            Task.FromResult(new ShellResult(exitCode, string.Empty, string.Empty, false));
    }

    private static string[] SplitLikeWindows(string commandLine)
    {
        IntPtr argv = CommandLineToArgvW(commandLine, out int count);
        try
        {
            return Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))!).ToArray();
        }
        finally { LocalFree(argv); }
    }

    [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
