using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-045: com a versão em uso em duas partes (2.8) e a do GitHub normalizada (2.8.0.0), a busca de atualização dizia
/// que havia versão nova, porque System.Version guarda -1 nas partes ausentes. As duas são comparadas normalizadas.
/// </summary>
public sealed class Bug045_VersaoSemZerosNaoPareceNova
{
    [Theory]
    [InlineData("v2.8", 2, 8)]
    [InlineData("2.8.0", 2, 8)]
    [InlineData("v2.8.0.0", 2, 8)]
    public async Task MesmaVersaoEscritaDeOutroJeitoEstaAtualizada(string tag, int major, int minor)
    {
        string version = tag.TrimStart('v');
        string json = $$"""
            {"tag_name":"{{tag}}","assets":[
              {"name":"GueibsOptimizer-Setup-{{version}}.exe","browser_download_url":"{{UpdateService.AllowedPrefix}}{{tag}}/GueibsOptimizer-Setup-{{version}}.exe"},
              {"name":"GueibsOptimizer-Setup-{{version}}.exe.sha256","browser_download_url":"{{UpdateService.AllowedPrefix}}{{tag}}/GueibsOptimizer-Setup-{{version}}.exe.sha256"}]}
            """;
        var svc = new UpdateService(new Logger(null), dryRun: true) { Current = new Version(major, minor), FetchLatestJson = _ => Task.FromResult(json) };
        Assert.Equal(new Version(major, minor, 0, 0), svc.Current);
        Assert.Equal(UpdateCheckOutcome.UpToDate, (await svc.CheckAsync()).Outcome);
    }
}
