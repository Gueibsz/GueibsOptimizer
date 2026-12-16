using GueibsOptimizer.Core;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests;

/// <summary>IA do Paint e Click to Do (políticas do Policy CSP WindowsAI). Registro em memória.</summary>
public sealed class MaisIaDesligadaTests
{
    private const string Paint = @"Software\Microsoft\Windows\CurrentVersion\Policies\Paint";
    private const string WindowsAi = @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI";

    [Theory]
    [InlineData("privacy.paint-ai-off", 19045, false)]
    [InlineData("privacy.paint-ai-off", 22000, false)]
    [InlineData("privacy.paint-ai-off", 22621, true)]
    [InlineData("privacy.click-to-do-off", 22631, false)]
    [InlineData("privacy.click-to-do-off", 26100, true)]
    public void SoNasVersoesQueTemORecurso(string id, int build, bool applicable)
    {
        using var sim = OsInfo.Simulate(build);
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find(id)!;
        Assert.Equal(applicable, t.IsApplicable());
        Assert.Equal(0, t.Points);
        Assert.False(t.InBoost);
    }

    [Fact]
    public async Task PaintGravaAsTresPoliticasEDesfazerApaga()
    {
        using var sim = OsInfo.Simulate(26100);
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find("privacy.paint-ai-off")!;
        await t.ApplyAsync();
        Assert.True(t.IsApplied());
        foreach (var name in new[] { "DisableImageCreator", "DisableCocreator", "DisableGenerativeFill" })
            Assert.Equal(RegistryValueData.DWord(1).Display(), sys.Registry.GetValue(RegHive.LocalMachine, Paint, name)!.Display());
        await t.RevertAsync();
        Assert.False(t.IsApplied());
        Assert.Null(sys.Registry.GetValue(RegHive.LocalMachine, Paint, "DisableImageCreator"));
    }

    [Fact]
    public async Task ClickToDoGravaAPoliticaEAvisaQueEPrevia()
    {
        using var sim = OsInfo.Simulate(26100);
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find("privacy.click-to-do-off")!;
        Assert.Contains("prévia", t.Notice);
        await t.ApplyAsync();
        Assert.Equal(RegistryValueData.DWord(1).Display(), sys.Registry.GetValue(RegHive.LocalMachine, WindowsAi, "DisableClickToDo")!.Display());
        await t.RevertAsync();
        Assert.Null(sys.Registry.GetValue(RegHive.LocalMachine, WindowsAi, "DisableClickToDo"));
    }
}
