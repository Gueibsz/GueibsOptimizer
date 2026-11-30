using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-044: "Reiniciar o Explorer" (e "Reconstruir cache de ícones") reabria o Explorer direto do app, que roda como
/// administrador. O Explorer herdava a elevação, e tudo o que a pessoa abrisse pela barra de tarefas rodaria como admin.
/// Achado no autoteste real (--suite fixes). Aqui nada roda de verdade: os processos e o taskkill são falsos.
/// </summary>
public class Bug044_ExplorerReabertoSemAdministrador
{
    private sealed class Spy
    {
        public int Unelevated, Elevated;
        public int Calls;
    }

    private static (FixesService Service, Spy Spy) Create(Func<int, int[]> pidsOnCall, bool unelevatedWorks, bool uacOn = true)
    {
        var registry = new InMemoryRegistry();
        var ctx = new TweakContext(new Logger(null), new BackupStore(Path.Combine(Path.GetTempPath(), $"b44-{Guid.NewGuid():N}.json")),
            dryRun: false, registry, new FakeProcessRunner(registry));
        var spy = new Spy();
        var service = new FixesService(ctx)
        {
            ExplorerPids = () => pidsOnCall(spy.Calls++),
            StartUnelevated = _ => { spy.Unelevated++; return unelevatedWorks; },
            HasUnelevatedToken = () => uacOn,
            StartDirect = _ => spy.Elevated++,
            Delay = _ => Task.CompletedTask
        };
        return (service, spy);
    }

    private static FixAction Explorer => FixesService.Actions.First(a => a.Key == "explorer");

    [Fact]
    public async Task QuandoOWindowsReabreOAppNaoAbreOutro()
    {
        // 1ª leitura: o Explorer antigo (100). Depois do taskkill o Windows abre um novo (200).
        var (service, spy) = Create(call => call == 0 ? [100] : call < 3 ? [] : [200], unelevatedWorks: true);
        var results = await service.RunAsync(Explorer, null, CancellationToken.None);
        var last = results[^1];
        Assert.True(last.Success);
        Assert.Equal("Explorer reaberto pelo Windows.", last.Output);
        Assert.Equal(0, spy.Unelevated);
        Assert.Equal(0, spy.Elevated);
    }

    [Fact]
    public async Task ProcessoAntigoQueAindaNaoSaiuNaoContaComoReaberto()
    {
        // O PID antigo continua aparecendo um tempo: não é o Explorer novo.
        var (service, spy) = Create(_ => [100], unelevatedWorks: true);
        await service.RunAsync(Explorer, null, CancellationToken.None);
        Assert.Equal(1, spy.Unelevated);
        Assert.Equal(0, spy.Elevated);
    }

    [Fact]
    public async Task SemOWindowsReabrirAbreSemAdministrador()
    {
        var (service, spy) = Create(call => call == 0 ? [100] : [], unelevatedWorks: true);
        var results = await service.RunAsync(Explorer, null, CancellationToken.None);
        Assert.True(results[^1].Success);
        Assert.Equal(1, spy.Unelevated);
        Assert.Equal(0, spy.Elevated);
    }

    [Fact]
    public async Task ElevadoSoComoUltimoRecursoEAvisando()
    {
        var (service, spy) = Create(call => call == 0 ? [100] : [], unelevatedWorks: false);
        var results = await service.RunAsync(Explorer, null, CancellationToken.None);
        Assert.Equal(1, spy.Elevated);
        Assert.False(results[^1].Success);
        Assert.Contains("administrador", results[^1].Output);
    }

    [Fact]
    public async Task ComUacDesligadoAbreDiretoSemAviso()
    {
        // UAC desligado: não existe versão sem administrador, o Explorer de sempre já é elevado. Abrir direto é o normal.
        var (service, spy) = Create(call => call == 0 ? [100] : [], unelevatedWorks: false, uacOn: false);
        var results = await service.RunAsync(Explorer, null, CancellationToken.None);
        Assert.True(results[^1].Success);
        Assert.Equal("Explorer aberto.", results[^1].Output);
        Assert.Equal(0, spy.Unelevated);
        Assert.Equal(1, spy.Elevated);
    }

    [Fact]
    public void NenhumCaminhoAbreOExplorerDireto()
    {
        // O cache de ícones também reabre o Explorer: os dois passam pelo mesmo caminho sem elevação.
        string code = Repo.Read("Services", "FixesService.cs");
        Assert.DoesNotContain("new ProcessStartInfo(\"explorer.exe\")", code);
        Assert.Equal(2, CountOf(code, "await StartExplorerAsync(killed)"));
    }

    private static int CountOf(string text, string value)
    {
        int count = 0;
        for (int i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + 1, StringComparison.Ordinal)) count++;
        return count;
    }
}
