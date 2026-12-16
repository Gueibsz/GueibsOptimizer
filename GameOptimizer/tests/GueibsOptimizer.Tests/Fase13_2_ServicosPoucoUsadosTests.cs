using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests;

/// <summary>13.2: serviços pouco usados (Data/services-useless.json). Registro em memória; nenhum serviço real muda.</summary>
public sealed class Fase13_2_ServicosPoucoUsadosTests
{
    private const string Svc = @"SYSTEM\CurrentControlSet\Services\";

    private static ServicesUselessFile Arquivo() => ServicesUseless.Parse(ServicesUseless.ReadEmbedded());

    [Fact]
    public void ListaFechadaSemProibidosSemWindowsSearchSemDuplicados()
    {
        var f = Arquivo();
        var names = f.Tweaks.SelectMany(t => t.Services).Select(s => s.Name).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(names, n => Assert.Contains(n, ServicesUseless.Candidates));
        Assert.DoesNotContain("WSearch", names, StringComparer.OrdinalIgnoreCase);
        foreach (var n in DeclarativeTweakLoader.ForbiddenServices)
        {
            Assert.DoesNotContain(n, names, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(f.Linked, l => l.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
        }
        Assert.All(f.Tweaks, t => { Assert.False(t.InBoost); Assert.Equal(0, t.Points); });
    }

    [Fact]
    public void SpoolerEXboxExigemConfirmacaoDupla()
    {
        var f = Arquivo();
        foreach (var t in f.Tweaks.Where(t => t.Services.Any(s => ServicesUseless.NeedConfirmation.Contains(s.Name))))
        {
            Assert.Equal("High", t.Risk);
            Assert.False(string.IsNullOrWhiteSpace(t.Notice));
        }
    }

    [Fact]
    public void ServicosJaCobertosApontamParaAjustesQueExistem()
    {
        using var sys = new FakeSystem();
        foreach (var l in Arquivo().Linked) Assert.NotNull(sys.Tweaks.Find(l.Tweak));
    }

    [Theory]
    [InlineData("""{"version":1,"notes":"","linked":[],"tweaks":[],"extra":1}""")]
    public void CampoDesconhecidoRecusaOArquivo(string json) =>
        Assert.Throws<DeclarativeValidationException>(() => ServicesUseless.Parse(json));

    [Theory]
    [InlineData("TermService")]
    [InlineData("WinDefend")]
    [InlineData("WSearch")]
    public void ServicoForaDaListaOuProibidoERecusado(string name)
    {
        var json = $$"""
        {"version":1,"notes":"","linked":[],"tweaks":[{"id":"services.x","category":"Windows","risk":"Low","points":0,"level":"Alto",
         "inBoost":false,"windowsVersions":[10,11],"name":"x","description":"x","services":[{"name":"{{name}}","startup":"Disabled","default":"Manual"}]}]}
        """;
        Assert.Throws<DeclarativeValidationException>(() => ServicesUseless.Parse(json));
    }

    [Fact]
    public async Task GuardaOTipoRealComInicioAtrasadoEDesfazExato()
    {
        using var sys = new FakeSystem();
        // Estado real diferente do padrão da lista: Automático com início atrasado.
        sys.Registry.SetValue(RegHive.LocalMachine, Svc + "Fax", "Start", RegistryValueData.DWord(2));
        sys.Registry.SetValue(RegHive.LocalMachine, Svc + "Fax", "DelayedAutostart", RegistryValueData.DWord(1));
        var t = sys.Tweaks.Find("services.fax-off")!;
        Assert.True(t.IsApplicable());
        await t.ApplyAsync();
        Assert.Equal(4, sys.Registry.GetValue(RegHive.LocalMachine, Svc + "Fax", "Start")!.Number);
        await t.RevertAsync();
        Assert.Equal(2, sys.Registry.GetValue(RegHive.LocalMachine, Svc + "Fax", "Start")!.Number);
        Assert.Equal(1, sys.Registry.GetValue(RegHive.LocalMachine, Svc + "Fax", "DelayedAutostart")!.Number);
    }

    [Fact]
    public void ServicoQueNaoExisteNaoEAplicavel()
    {
        using var sys = new FakeSystem();
        sys.Registry.DeleteValue(RegHive.LocalMachine, Svc + "RetailDemo", "Start");
        sys.Registry.DeleteEmptyKey(RegHive.LocalMachine, Svc + "RetailDemo");
        Assert.False(sys.Tweaks.Find("services.retaildemo-off")!.IsApplicable());
    }

    [Fact]
    public async Task RestaurarServicosOriginaisDesfazSoOsServicos()
    {
        using var sys = new FakeSystem();
        sys.Registry.SetValue(RegHive.LocalMachine, Svc + "Fax", "Start", RegistryValueData.DWord(3));
        await sys.Tweaks.Find("services.fax-off")!.ApplyAsync();
        await sys.Tweaks.Find("windows.menu-show-delay")!.ApplyAsync();
        var restore = new RestorationService(sys.Tweaks, sys.Context.Backup, sys.Context.Registry, sys.Context.Logger);
        Assert.Equal(["services.fax-off"], restore.ServiceTweakIds());
        Assert.Empty(await restore.UndoServicesAsync());
        Assert.Equal(3, sys.Registry.GetValue(RegHive.LocalMachine, Svc + "Fax", "Start")!.Number);
        Assert.True(sys.Tweaks.Find("windows.menu-show-delay")!.IsApplied());
    }
}
