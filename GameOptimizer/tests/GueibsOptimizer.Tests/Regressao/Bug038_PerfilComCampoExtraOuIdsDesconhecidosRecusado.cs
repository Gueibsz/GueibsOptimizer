using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-038: a importação de .gopro aceitava um arquivo com campo extra ("run": "powershell ...") e um arquivo só com
/// ids desconhecidos (virava um perfil vazio, que ao aplicar desfazia todos os ajustes). O comando nunca era executado,
/// mas o arquivo deveria ser recusado: o schema do perfil é fechado.
/// </summary>
public class Bug038_PerfilComCampoExtraOuIdsDesconhecidosRecusado
{
    private static ProfileService Service(FakeSystem sys) =>
        new(sys.Tweaks, new Logger(null), Path.Combine(Path.GetTempPath(), $"gueibs-perfis-{Guid.NewGuid():N}"));

    [Theory]
    [InlineData("""{"format":"GueibsOptimizer.Profile","version":1,"name":"x","tweaks":["power.plan"],"run":"powershell -c evil"}""")]
    [InlineData("""{"format":"GueibsOptimizer.Profile","version":1,"name":"x","tweaks":["power.plan"],"command":"cmd /c del"}""")]
    [InlineData("""{"format":"GueibsOptimizer.Profile","version":1,"name":"x","tweaks":["id.que.nao.existe","outro.desconhecido"]}""")]
    public void ArquivoERecusado(string json)
    {
        using var sys = new FakeSystem();
        var v = Service(sys).ValidateJson(json);
        Assert.False(v.IsValid);
        Assert.NotEmpty(v.Errors);
    }

    [Fact]
    public void PerfilExportadoPeloProprioAppContinuaValido()
    {
        using var sys = new FakeSystem();
        var service = Service(sys);
        var path = Path.Combine(Path.GetTempPath(), $"gueibs-{Guid.NewGuid():N}.gopro");
        try
        {
            service.Export(new Models.Profile { Name = "Meu", Description = "d", Tweaks = ["power.plan"] }, path);
            Assert.True(service.Validate(path).IsValid);
            // Lista vazia legítima (perfil salvo sem nenhum ajuste aplicado) continua aceita.
            Assert.True(service.ValidateJson("""{"format":"GueibsOptimizer.Profile","version":1,"name":"vazio","tweaks":[]}""").IsValid);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("Campo desconhecido no perfil: {0}.")]
    [InlineData("Nenhum ajuste do perfil existe nesta versão do app.")]
    public void MensagensTemTraducao(string key) => Repo.AssertTranslated(key);
}
