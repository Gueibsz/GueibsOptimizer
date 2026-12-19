using System.Runtime.InteropServices;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests;

/// <summary>
/// Correções rápidas novas (DNS, IP, impressora, áudio, Bluetooth, Explorer e driver de vídeo), sempre em --dry-run:
/// o que é executado é o que o cartão mostra, os serviços parados sempre voltam, mesmo cancelando, e nada toca nos
/// serviços de acesso remoto.
/// </summary>
public class CorrecoesRapidasTests
{
    private static FixAction Action(string key) => FixesService.Actions.Single(a => a.Key == key);

    private static async Task<(IReadOnlyList<FixStepResult> Steps, List<string> Logged)> DryRun(string key, CancellationToken ct = default)
    {
        using var reg = new TestRegistryKey();
        var logged = new List<string>();
        reg.Logger.EntryLogged += e => logged.Add(e.Message);
        // Fila de impressão falsa: o teste nunca lê a pasta real do spool, que só abre como administrador (BUG-060).
        var svc = new FixesService(reg.CreateContext(dryRun: true)) { ListSpoolFiles = () => FakeSpool };
        var steps = await svc.RunAsync(Action(key), null, ct);
        return (steps, logged);
    }

    private static readonly string[] FakeSpool = [@"C:\fila-falsa\00001.SPL", @"C:\fila-falsa\00001.SHD"];

    [Theory]
    [InlineData("dns-flush", new[] { "ipconfig /flushdns" })]
    [InlineData("ip-renew", new[] { "ipconfig /release", "ipconfig /renew" })]
    [InlineData("bluetooth", new[] { "net stop bthserv", "net start bthserv" })]
    [InlineData("audio", new[] { "net stop AudioEndpointBuilder /y", "net start AudioEndpointBuilder", "net start Audiosrv" })]
    public async Task ExecutaExatamenteOQueOCartaoMostra(string key, string[] commands)
    {
        Assert.Equal(commands, Action(key).Commands);
        var (steps, logged) = await DryRun(key);
        Assert.Equal(commands, steps.Select(s => s.Display));
        Assert.All(steps, s => Assert.True(s.Success));
        Assert.All(commands, c => Assert.Contains(logged, m => m.Contains(c)));
    }

    [Fact]
    public async Task ImpressoraParaLimpaAFilaEReligaOSpooler()
    {
        var (steps, logged) = await DryRun("printer");
        Assert.Equal(3, steps.Count);
        Assert.Equal("net stop Spooler", steps[0].Display);
        Assert.StartsWith("del ", steps[1].Display);
        Assert.EndsWith(@"System32\spool\PRINTERS\*", steps[1].Display);
        Assert.Equal("Simulação: 2 arquivo(s) da fila de impressão seriam apagados.", steps[1].Output);
        Assert.Contains(logged, m => m.Contains(@"Apagar C:\fila-falsa\00001.SPL"));
        Assert.Equal("net start Spooler", steps[2].Display);
        Assert.Contains(logged, m => m.Contains("net start Spooler"));
    }

    [Theory]
    [InlineData("printer", "net start Spooler")]
    [InlineData("bluetooth", "net start bthserv")]
    [InlineData("audio", "net start Audiosrv")]
    [InlineData("explorer", "Abrir o Explorer")]
    public async Task CanceladoAntesDeComecarAindaLigaDeNovo(string key, string started)
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var reg = new TestRegistryKey();
        var logged = new List<string>();
        reg.Logger.EntryLogged += e => logged.Add(e.Message);
        var svc = new FixesService(reg.CreateContext(dryRun: true)) { ListSpoolFiles = () => FakeSpool };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => svc.RunAsync(Action(key), null, cts.Token));
        Assert.Contains(logged, m => m.Contains(started));
    }

    [Fact]
    public async Task ExplorerFechaEAbreDeNovo()
    {
        var (steps, logged) = await DryRun("explorer");
        Assert.Equal(["taskkill /f /im explorer.exe", "explorer"], steps.Select(s => s.Display));
        Assert.Contains(logged, m => m.Contains("Abrir o Explorer"));
    }

    [Fact]
    public async Task DriverDeVideoEmSimulacaoNaoEnviaTeclas()
    {
        var (steps, logged) = await DryRun("video-driver");
        var step = Assert.Single(steps);
        Assert.Equal("Win+Ctrl+Shift+B", step.Display);
        Assert.Equal("[simulação]", step.Output);
        Assert.Contains(logged, m => m.Contains("Win+Ctrl+Shift+B"));
    }

    [Fact]
    public void AtalhoDoDriverApertaEmOrdemESoltaAoContrario()
    {
        var keys = FixesService.VideoDriverInputs().Select(FixesService.Describe).ToList();
        const ushort win = 0x5B, ctrl = 0x11, shift = 0x10, b = 0x42;
        Assert.Equal([(win, false), (ctrl, false), (shift, false), (b, false), (b, true), (shift, true), (ctrl, true), (win, true)], keys);
        // O SendInput recusa a chamada se o cbSize não for o do INPUT do Windows (40 bytes em 64 bits, 28 em 32 bits).
        Assert.Equal(IntPtr.Size == 8 ? 40 : 28, Marshal.SizeOf<FixesService.Input>());
    }

    [Fact]
    public void NenhumaCorrecaoMexeEmAcessoRemotoOuFirewall()
    {
        string[] forbidden = ["TermService", "UmRdpService", "SessionEnv", "Dnscache", "Dhcp", "NlaSvc", "LanmanWorkstation", "Netman", "wlansvc", "RemoteAccess", "firewall", "advfirewall"];
        var commands = FixesService.Actions.Where(a => a.Key is not ("network" or "windows-update")).SelectMany(a => a.Commands);
        Assert.All(commands, c => Assert.DoesNotContain(forbidden, f => c.Contains(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void CorrecoesNovasSaoDeRiscoBaixoESemReinicio()
    {
        foreach (var key in new[] { "dns-flush", "ip-renew", "printer", "audio", "bluetooth", "explorer", "video-driver" })
        {
            Assert.Equal(TweakRisk.Low, Action(key).Risk);
            Assert.False(Action(key).NeedsReboot);
        }
    }
}
