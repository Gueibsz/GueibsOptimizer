using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>13.6: adaptador de rede. Tudo com fakes: nenhum adaptador real é lido ou mudado.</summary>
public sealed class Fase13_6_AdaptadorDeRedeTests : IDisposable
{
    private readonly string _backupPath = Path.Combine(Path.GetTempPath(), $"gueibs-net-test-{Guid.NewGuid():N}.json");
    public void Dispose() { if (File.Exists(_backupPath)) File.Delete(_backupPath); }

    private const string ReadJson = """
        {"properties":[
          {"keyword":"*LsoV2IPv4","name":"Large Send Offload V2 (IPv4)","value":"1","display":"Enabled","valid":["0","1"]},
          {"keyword":"*LsoV2IPv6","name":"Large Send Offload V2 (IPv6)","value":"0","display":"Disabled","valid":["0","1"]},
          {"keyword":"*EEE","name":"Energy-Efficient Ethernet","value":"1","display":"Enabled","valid":["0","1"]},
          {"keyword":"*SpeedDuplex","name":"Speed & Duplex","value":"0","display":"Auto","valid":["0","1","2","4","6"]},
          {"keyword":"EnableGreenEthernet","name":"Green Ethernet","value":"1","display":"Enabled","valid":[]},
          {"keyword":"*JumboPacket","name":"Jumbo Packet","value":"1514","display":"Disabled","valid":["1514","9014"]}
        ],"allowTurnOff":"Enabled"}
        """;

    [Fact]
    public void ParserEPlanoSoComOQueODriverAceita()
    {
        var (props, turnOff) = NetworkAdapterTuning.ParseProperties(ReadJson);
        Assert.Equal(6, props.Count);
        Assert.Equal("Enabled", turnOff);
        var plan = NetworkAdapterTuning.Plan(props, turnOff);
        Assert.Equal(["*LsoV2IPv4", "*EEE", NetworkAdapterTuning.PowerKeyword], plan.Select(c => c.Keyword));
        Assert.All(plan, c => Assert.NotEqual(c.From, c.To));
    }

    [Fact]
    public void ParserAceitaObjetoUnicoEValidComoTexto()
    {
        var (props, turnOff) = NetworkAdapterTuning.ParseProperties(
            """{"properties":{"keyword":"*EEE","name":"EEE","value":"1","display":"On","valid":"0"},"allowTurnOff":"Unsupported"}""");
        Assert.Equal(["0"], Assert.Single(props).ValidValues);
        Assert.Null(turnOff);
    }

    [Fact]
    public void ListaDeAdaptadores()
    {
        var one = NetworkAdapterTuning.ParseAdapters("""{"name":"Ethernet","description":"Realtek","ifIndex":7,"isDefaultRoute":true}""");
        Assert.True(Assert.Single(one).IsDefaultRoute);
        Assert.Empty(NetworkAdapterTuning.ParseAdapters("[]"));
        Assert.Equal(2, NetworkAdapterTuning.ParseAdapters("""[{"name":"A","ifIndex":1},{"name":"B","ifIndex":2},{"name":"","ifIndex":3}]""").Count);
    }

    [Fact]
    public void ScriptNuncaMexeEmVelocidadeNemAceitaValorEstranho()
    {
        Assert.Throws<InvalidDataException>(() => NetworkAdapterTuning.WriteScript("Ethernet", [new("*SpeedDuplex", "x", "0", "1")], true));
        Assert.Throws<InvalidDataException>(() => NetworkAdapterTuning.WriteScript("Ethernet", [new("*EEE", "x", "1", "0; Restart-Computer")], true));
        Assert.Throws<InvalidDataException>(() => NetworkAdapterTuning.WriteScript("Ethernet", [new(NetworkAdapterTuning.PowerKeyword, "x", "Enabled", "Off")], true));
        string s = NetworkAdapterTuning.WriteScript("Eth’; x", [new("*EEE", "x", "1", "0")], true);
        Assert.Contains("$_.Name -eq 'Eth’’; x'", s);
        Assert.Contains("WildcardPattern]::Escape", s);
        Assert.StartsWith("$ProgressPreference = 'SilentlyContinue'", s);
    }

    [Fact]
    public void NenhumScriptTocaEmDnsFirewallOuIp()
    {
        foreach (var s in new[] { NetworkAdapterTuning.ListScript(), NetworkAdapterTuning.ReadScript("A"),
                     NetworkAdapterTuning.WriteScript("A", [new("*EEE", "x", "1", "0"), new(NetworkAdapterTuning.PowerKeyword, "x", "Enabled", "Disabled")], true) })
            foreach (var bad in new[] { "DnsClient", "Firewall", "NetIPAddress", "Disable-NetAdapter", "Restart-NetAdapter", "netsh", "SpeedDuplex" })
                Assert.DoesNotContain(bad, s, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BackupGuardaOPrimeiroOriginal()
    {
        var store = new NetAdapterBackupStore(_backupPath);
        store.Remember("Ethernet", [new("*EEE", "EEE", "1", "0")]);
        store.Remember("Ethernet", [new("*EEE", "EEE", "0", "0")]); // reaplicado: o original "1" fica
        Assert.Equal("1", Assert.Single(store.Get("Ethernet")).From);
        store.Forget("Ethernet");
        Assert.Empty(store.Get("Ethernet"));
    }

    [Fact]
    public async Task RelogioSimuladoSemConfirmarVolta()
    {
        var clock = new TaskCompletionSource();
        var guard = new RevertGuard((_, _) => clock.Task);
        var wait = guard.WaitAsync();
        Assert.True(guard.IsWaiting);
        clock.SetResult(); // passaram os 60 s
        Assert.False(await wait);
    }

    [Fact]
    public async Task RelogioSimuladoConfirmadoMantem()
    {
        var guard = new RevertGuard((t, ct) => Task.Delay(Timeout.Infinite, ct));
        var wait = guard.WaitAsync();
        guard.Confirm();
        Assert.True(await wait);
        Assert.Equal(TimeSpan.FromSeconds(60), RevertGuard.Window);
    }

    private sealed class FakeShell : INetAdapterShell
    {
        public List<string> Writes { get; } = [];
        public Task<ShellResult> ReadAsync(string script) => Task.FromResult(script.Contains("Get-NetRoute")
            ? new ShellResult(0, """{"name":"Ethernet","description":"x","ifIndex":7,"isDefaultRoute":true}""", "", false)
            : new ShellResult(0, ReadJson, "", false));
        public Task<ShellResult> WriteAsync(string description, string script) { Writes.Add(script); return Task.FromResult(new ShellResult(0, "", "", false)); }
    }

    private sealed class Dialogs(params bool[] answers) : IDialogService
    {
        private int _i;
        public int Asked => _i;
        public bool Confirm(string title, string message) => _i < answers.Length && answers[_i++];
        public void Info(string title, string message) { }
        public void Error(string title, string message) { }
        public string? PickOpenFile(string filter) => null;
        public string? PickSaveFile(string filter, string defaultName) => null;
        public void CopyText(string text) { }
    }

    private async Task<(NetworkAdapterViewModel Vm, FakeShell Shell, TaskCompletionSource Clock)> Ready(Dialogs d, bool remote = false)
    {
        var shell = new FakeShell();
        var clock = new TaskCompletionSource();
        var vm = new NetworkAdapterViewModel(shell, new NetAdapterBackupStore(_backupPath), d, new Logger(null))
        {
            IsRemoteSession = () => remote,
            Delay = (t, ct) => t == RevertGuard.Window ? clock.Task : Task.CompletedTask,
        };
        await vm.LoadAdaptersCommand.ExecuteAsync(null);
        await vm.ReadPropertiesCommand.ExecuteAsync(null);
        return (vm, shell, clock);
    }

    [Fact]
    public async Task SessaoRemotaRecusaSemPerguntar()
    {
        var d = new Dialogs(true, true);
        var (vm, shell, _) = await Ready(d, remote: true);
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Empty(shell.Writes);
        Assert.Equal(0, d.Asked);
        Assert.StartsWith("Recusado", vm.Lines[0]);
    }

    [Fact]
    public async Task UnicoAdaptadorComInternetPedeDuasConfirmacoes()
    {
        var d = new Dialogs(true, false);
        var (vm, shell, _) = await Ready(d);
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(2, d.Asked);
        Assert.Empty(shell.Writes);
    }

    [Fact]
    public async Task SemConfirmarEm60sVoltaAoOriginalExato()
    {
        var (vm, shell, clock) = await Ready(new Dialogs(true, true));
        var apply = vm.ApplyCommand.ExecuteAsync(null);
        while (!vm.IsWaitingConfirm) await Task.Delay(5);
        Assert.True(vm.HasBackup);
        clock.SetResult();
        await apply;
        Assert.Equal(2, shell.Writes.Count);
        Assert.Contains("-RegistryKeyword '*EEE' -RegistryValue '0'", shell.Writes[0]);
        Assert.Contains("-RegistryKeyword '*EEE' -RegistryValue '1'", shell.Writes[1]);
        Assert.Contains("-RegistryKeyword '*LsoV2IPv4' -RegistryValue '1'", shell.Writes[1]);
        Assert.Contains("-AllowComputerToTurnOffDevice 'Enabled'", shell.Writes[1]);
        Assert.False(vm.HasBackup);
    }

    [Fact]
    public async Task ConfirmadoMantemEOriginalFicaGuardado()
    {
        var (vm, shell, _) = await Ready(new Dialogs(true, true));
        var apply = vm.ApplyCommand.ExecuteAsync(null);
        while (!vm.IsWaitingConfirm) await Task.Delay(5);
        vm.KeepCommand.Execute(null);
        await apply;
        Assert.Single(shell.Writes);
        Assert.True(vm.HasBackup);
        await vm.RestoreOriginalsCommand.ExecuteAsync(null);
        Assert.Equal(2, shell.Writes.Count);
        Assert.False(vm.HasBackup);
    }
}
