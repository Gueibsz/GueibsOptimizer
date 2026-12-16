using GueibsOptimizer.Services.Tweaks;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-055: Spooler em Manual e os serviços do Xbox (risco Alto, confirmação dupla) entraram no nível "Alto".
/// No app, risco Alto só existe no nível Extremo. A lista de serviços agora recusa risco High fora do Extremo.
/// </summary>
public sealed class Bug055_RiscoAltoSoNoExtremo
{
    [Fact]
    public void ServicosDeRiscoAltoFicamNoExtremo() =>
        Assert.All(ServicesUseless.Parse(ServicesUseless.ReadEmbedded()).Tweaks.Where(t => t.Risk == "High"),
            t => Assert.Equal("Extremo", t.Level));

    [Fact]
    public void ArquivoComRiscoAltoForaDoExtremoERecusado()
    {
        const string json = """
            {"version":1,"notes":"","linked":[],"tweaks":[{"id":"services.spooler-x","category":"Windows","risk":"High","points":0,"level":"Alto","inBoost":false,
             "windowsVersions":[10,11],"name":"x","description":"x","notice":"x","info":{"long":"x","benefit":"x","risk":"x","notes":"x"},
             "services":[{"name":"Spooler","startup":"Manual","default":"Automatic"}]}]}
            """;
        var ex = Assert.Throws<DeclarativeValidationException>(() => ServicesUseless.Parse(json));
        Assert.Contains(ex.Errors, e => e.Contains("nível Extremo"));
    }
}
