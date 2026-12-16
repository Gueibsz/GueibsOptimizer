using GueibsOptimizer.Services.Tweaks;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-054: "services.remote-registry-off" gravava Desativado no RemoteRegistry, que já vem Desativado no Windows 10/11.
/// O ajuste não mudava nada e aparecia como aplicado num Windows padrão. A lista agora recusa alvo igual ao padrão.
/// </summary>
public sealed class Bug054_AjusteNaoGravaOPadraoDoWindows
{
    [Fact]
    public void ListaNaoTemServicoQueJaEstaNoPadrao()
    {
        var file = ServicesUseless.Parse(ServicesUseless.ReadEmbedded());
        Assert.DoesNotContain(file.Tweaks, t => t.Id == "services.remote-registry-off");
        Assert.All(file.Tweaks.SelectMany(t => t.Services), s => Assert.NotEqual(s.Default, s.Startup, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void ArquivoComAlvoIgualAoPadraoERecusado()
    {
        const string json = """
            {"version":1,"notes":"","linked":[],"tweaks":[{"id":"services.fax-x","category":"Windows","risk":"Low","points":0,"level":"Alto","inBoost":false,
             "windowsVersions":[10,11],"name":"x","description":"x","info":{"long":"x","benefit":"x","risk":"x","notes":"x"},
             "services":[{"name":"Fax","startup":"Manual","default":"Manual"}]}]}
            """;
        var ex = Assert.Throws<DeclarativeValidationException>(() => ServicesUseless.Parse(json));
        Assert.Contains(ex.Errors, e => e.Contains("por padrão"));
    }
}
