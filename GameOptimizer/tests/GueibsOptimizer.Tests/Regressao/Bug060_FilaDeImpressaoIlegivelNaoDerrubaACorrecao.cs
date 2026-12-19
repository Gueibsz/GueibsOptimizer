using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-060: a correção "Impressora" lia a pasta real C:\Windows\System32\spool\PRINTERS mesmo em simulação. Sem
/// administrador o Windows nega a leitura, a exceção derrubava a correção inteira, e o teste xUnit dela dependia do PC.
/// Agora a leitura é trocável (os testes usam uma fila falsa) e a leitura negada vira um passo com falha explicada,
/// com o Spooler ligado de novo do mesmo jeito.
/// </summary>
public sealed class Bug060_FilaDeImpressaoIlegivelNaoDerrubaACorrecao
{
    [Fact]
    public async Task LeituraNegada_ViraPassoComFalha_EOSpoolerVolta()
    {
        using var reg = new TestRegistryKey();
        var logged = new List<string>();
        reg.Logger.EntryLogged += e => logged.Add(e.Message);
        var svc = new FixesService(reg.CreateContext(dryRun: true))
        {
            ListSpoolFiles = () => throw new UnauthorizedAccessException("Acesso negado (teste).")
        };

        var steps = await svc.RunAsync(FixesService.Actions.Single(a => a.Key == "printer"), null, CancellationToken.None);

        Assert.Equal(["net stop Spooler", $@"del {FixesService.SpoolDir}\*", "net start Spooler"], steps.Select(s => s.Display));
        Assert.False(steps[1].Success);
        Assert.Equal("Simulação: a fila de impressão seria limpa, mas não foi possível lê-la agora: Acesso negado (teste).", steps[1].Output);
        Assert.Contains(logged, m => m.Contains("net start Spooler"));
    }

    [Fact]
    public async Task FilaVazia_NaoPrecisaDaPastaReal()
    {
        using var reg = new TestRegistryKey();
        var svc = new FixesService(reg.CreateContext(dryRun: true)) { ListSpoolFiles = () => [] };

        var steps = await svc.RunAsync(FixesService.Actions.Single(a => a.Key == "printer"), null, CancellationToken.None);

        Assert.True(steps[1].Success);
        Assert.Equal("Simulação: 0 arquivo(s) da fila de impressão seriam apagados.", steps[1].Output);
    }
}
