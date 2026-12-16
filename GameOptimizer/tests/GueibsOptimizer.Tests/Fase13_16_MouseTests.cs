using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>13.16: mouse por VID/PID e allowlists. Dispositivos e links falsos: nada é aberto nem lido do PC.</summary>
public sealed class Fase13_16_MouseTests
{
    [Theory]
    [InlineData(@"HID\VID_046D&PID_C08B&MI_00\7&1A2B", "046D", "C08B")]
    [InlineData(@"HID\vid_1532&pid_0099\8&abc", "1532", "0099")]
    [InlineData(@"ACPI\PNP0F13\4&123", null, null)]
    public void LeVidPid(string id, string? vid, string? pid)
    {
        var r = PeripheralSources.ParseDeviceId(id);
        Assert.Equal(vid, r?.Vid);
        Assert.Equal(pid, r?.Pid);
    }

    [Fact]
    public void FabricanteConhecidoTemLinkOficialDaAllowlist()
    {
        var f = PeripheralSources.Default;
        var mice = PeripheralSources.Identify([@"HID\VID_046D&PID_C08B&MI_00\1", @"HID\VID_046D&PID_C08B&MI_01\2", @"HID\VID_ABCD&PID_0001\3", null], f);
        Assert.Equal(2, mice.Count);
        Assert.Equal("Logitech", mice[0].Vendor!.Name);
        Assert.Null(mice[1].Vendor);
        Assert.All(f.Vendors, v => Assert.True(SafeLinks.IsAllowed(v.Url), v.Url));
        Assert.True(SafeLinks.IsAllowed(f.OpenMouse!.Url));
    }

    [Theory]
    [InlineData("""{"version":1,"notes":"","hosts":[],"vendors":[],"openMouse":{"url":"https://github.com/x","license":"x","note":"x"},"extra":1}""")]
    [InlineData("""{"version":1,"notes":"","hosts":["a.com"],"vendors":[{"vid":"046D","name":"L","software":"S","url":"https://evil.com/x"}],"openMouse":{"url":"https://github.com/x","license":"x","note":"x"}}""")]
    [InlineData("""{"version":1,"notes":"","hosts":["a.com"],"vendors":[{"vid":"046D","name":"L","software":"S","url":"https://a.com/x"},{"vid":"046D","name":"L","software":"S","url":"https://a.com/y"}],"openMouse":{"url":"https://github.com/x","license":"x","note":"x"}}""")]
    [InlineData("""{"version":1,"notes":"","hosts":["a.com"],"vendors":[{"vid":"046D","name":"L","software":"S","url":"http://a.com/x"}],"openMouse":{"url":"https://github.com/x","license":"x","note":"x"}}""")]
    public void ArquivoInvalidoERecusado(string json) => Assert.Throws<InvalidDataException>(() => PeripheralSources.Parse(json));

    [Fact]
    public void AllowlistsSemRepetidoESemServicoProibido()
    {
        var sources = SafeLinks.Parse(SafeLinks.ReadEmbedded("sources.json"));
        Assert.Equal(sources.Hosts.Count, sources.Hosts.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var all = string.Join("\n", new[] { "sources.json", "peripheral-sources.json", "services-useless.json", "thermal-ranges.json" }.Select(SafeLinks.ReadEmbedded));
        var useless = ServicesUseless.Parse(ServicesUseless.ReadEmbedded()).Tweaks.SelectMany(t => t.Services).Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var forbidden in DeclarativeTweakLoader.ForbiddenServices)
        {
            Assert.DoesNotContain(forbidden, useless);
            Assert.DoesNotContain($"\"{forbidden}\"", all, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task OpenMouseSoAbreDepoisDoAvisoEDetectarNaoAbreNada()
    {
        var opened = new List<string>();
        var vm = new MousePeripheralsViewModel(new AnswerDialogs(false), new Logger(null))
        {
            Read = () => [@"HID\VID_1532&PID_0099\1"],
            OpenLink = u => { opened.Add(u); return true; }
        };
        await vm.DetectCommand.ExecuteAsync(null);
        Assert.Equal("Razer", Assert.Single(vm.Rows).Title);
        Assert.Empty(opened);
        vm.OpenOpenMouseCommand.Execute(null);
        Assert.Empty(opened); // recusou o aviso
        var yes = new MousePeripheralsViewModel(new AnswerDialogs(true), new Logger(null)) { OpenLink = u => { opened.Add(u); return true; } };
        yes.OpenOpenMouseCommand.Execute(null);
        Assert.Equal(["https://github.com/OpenMouse-Project/openmouse"], opened);
    }

    private sealed class AnswerDialogs(bool answer) : IDialogService
    {
        public bool Confirm(string title, string message) => answer;
        public void Info(string title, string message) { }
        public void Error(string title, string message) { }
        public string? PickOpenFile(string filter) => null;
        public string? PickSaveFile(string filter, string defaultName) => null;
        public void CopyText(string text) { }
    }
}
