using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>13.8: kit de reparo. SFC, DISM, CHKDSK, flushdns, renovar IP e limpeza já existiam; entram o MRT e a recusa remota.</summary>
public sealed class Fase13_8_KitDeReparoTests
{
    [Fact]
    public async Task MrtSoDetectaEMostraOComandoAntes()
    {
        var mrt = FixesService.Actions.Single(a => a.Key == "mrt");
        Assert.Equal(["mrt /Q /N"], mrt.Commands);
        Assert.DoesNotContain("/F:Y", string.Join(" ", FixesService.MrtArgs));
        using var reg = new TestRegistryKey();
        var logged = new List<string>();
        reg.Logger.EntryLogged += e => logged.Add(e.Message);
        var steps = await new FixesService(reg.CreateContext(dryRun: true)).RunAsync(mrt, null, CancellationToken.None);
        Assert.True(Assert.Single(steps).Success);
        Assert.Contains(logged, m => m.Contains("mrt /Q /N"));
    }

    [Theory]
    [InlineData("ip-renew")]
    [InlineData("network")]
    public async Task SessaoRemotaRecusaOQueDerrubaAConexao(string key)
    {
        var dialogs = new CountingDialogs();
        var vm = new FixesViewModel(null!, null!, dialogs, new Logger(null)) { IsRemoteSession = () => true };
        await vm.RunCommand.ExecuteAsync(vm.Cards.Single(c => c.Action.Key == key));
        Assert.Equal(0, dialogs.Asked);
        Assert.StartsWith("Recusado", vm.Status);
    }

    [Fact]
    public void JaExistiam()
    {
        var keys = FixesService.Actions.Select(a => a.Key).ToHashSet();
        Assert.Superset(new HashSet<string> { "dns-flush", "ip-renew", "network", "windows-update" }, keys);
        Assert.Contains("ipconfig /release", FixesService.Actions.Single(a => a.Key == "ip-renew").Commands);
    }

    private sealed class CountingDialogs : IDialogService
    {
        public int Asked { get; private set; }
        public bool Confirm(string title, string message) { Asked++; return false; }
        public void Info(string title, string message) { }
        public void Error(string title, string message) { }
        public string? PickOpenFile(string filter) => null;
        public string? PickSaveFile(string filter, string defaultName) => null;
        public void CopyText(string text) { }
    }
}
