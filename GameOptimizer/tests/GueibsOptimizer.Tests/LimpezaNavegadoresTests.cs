using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>
/// Limpeza do cache de navegadores numa pasta de teste que imita o %LOCALAPPDATA% (nada do PC real é lido ou apagado):
/// só as subpastas de cache entram, o perfil (senhas, histórico, cookies) fica, e navegador aberto é pulado.
/// </summary>
public sealed class LimpezaNavegadoresTests : IDisposable
{
    private readonly string _local = Path.Combine(Path.GetTempPath(), $"gueibs-navegadores-{Guid.NewGuid():N}");

    public LimpezaNavegadoresTests()
    {
        Make(@"Google\Chrome\User Data\Default\Cache\Cache_Data\f_000001", 1000);
        Make(@"Google\Chrome\User Data\Default\Code Cache\js\index", 200);
        Make(@"Google\Chrome\User Data\Default\Login Data", 50);
        Make(@"Google\Chrome\User Data\Default\History", 50);
        Make(@"Google\Chrome\User Data\Profile 1\GPUCache\data_0", 300);
        Make(@"Google\Chrome\User Data\System Profile\Cache\x", 10); // não é perfil de usuário
        Make(@"Microsoft\Edge\User Data\Default\Cache\Cache_Data\f_1", 400);
        Make(@"Mozilla\Firefox\Profiles\abc.default-release\cache2\entries\A1", 500);
        Make(@"Mozilla\Firefox\Profiles\abc.default-release\places.sqlite", 50);
    }

    public void Dispose()
    {
        try { Directory.Delete(_local, recursive: true); } catch (IOException) { }
    }

    private void Make(string relative, int size)
    {
        string path = Path.Combine(_local, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
    }

    private string P(string relative) => Path.Combine(_local, relative);

    [Fact]
    public void ListaSoAsPastasDeCacheDosPerfis()
    {
        var dirs = CleanupService.BrowserCacheDirs(_local);
        Assert.Equal(
            new[]
            {
                ("Chrome", "chrome", P(@"Google\Chrome\User Data\Default\Cache")),
                ("Chrome", "chrome", P(@"Google\Chrome\User Data\Default\Code Cache")),
                ("Chrome", "chrome", P(@"Google\Chrome\User Data\Profile 1\GPUCache")),
                ("Edge", "msedge", P(@"Microsoft\Edge\User Data\Default\Cache")),
                ("Firefox", "firefox", P(@"Mozilla\Firefox\Profiles\abc.default-release\cache2"))
            }.OrderBy(d => d.Item3),
            dirs.Select(d => (d.Browser, d.Process, d.Path)).OrderBy(d => d.Path));
    }

    [Fact]
    public void SemNavegadorInstaladoNaoHaPastas() =>
        Assert.Empty(CleanupService.BrowserCacheDirs(Path.Combine(_local, "vazio")));

    [Fact]
    public void CategoriaVemDesligadaPorPadrao()
    {
        var category = CleanupService.Categories().Single(c => c.Kind == CleanupKind.BrowserCache);
        Assert.False(category.DefaultSelected);
        Assert.Equal(category.Paths.Count, category.Browsers!.Count);
    }

    private CleanupCategory Category()
    {
        var browsers = CleanupService.BrowserCacheDirs(_local);
        return CleanupService.Categories().Single(c => c.Kind == CleanupKind.BrowserCache) with
        {
            Paths = browsers.Select(b => b.Path).ToList(),
            Browsers = browsers
        };
    }

    [Fact]
    public async Task ApagaOCacheEPreservaOPerfil()
    {
        var logger = new Logger(null);
        var cleanup = new CleanupService(new Shell(logger, dryRun: true), logger, dryRun: false) { IsProcessRunning = _ => false };
        var r = await cleanup.CleanAsync([Category()]);

        Assert.Equal(1000 + 200 + 300 + 400 + 500, r.FreedBytes);
        Assert.Null(r.SkippedOpen);
        Assert.False(File.Exists(P(@"Google\Chrome\User Data\Default\Cache\Cache_Data\f_000001")));
        Assert.True(Directory.Exists(P(@"Google\Chrome\User Data\Default\Cache")), "a pasta de cache em si fica");
        Assert.True(File.Exists(P(@"Google\Chrome\User Data\Default\Login Data")));
        Assert.True(File.Exists(P(@"Google\Chrome\User Data\Default\History")));
        Assert.True(File.Exists(P(@"Google\Chrome\User Data\System Profile\Cache\x")));
        Assert.True(File.Exists(P(@"Mozilla\Firefox\Profiles\abc.default-release\places.sqlite")));
    }

    [Fact]
    public async Task NavegadorAbertoEPulado()
    {
        var logger = new Logger(null);
        var cleanup = new CleanupService(new Shell(logger, dryRun: true), logger, dryRun: false) { IsProcessRunning = p => p == "chrome" };
        var r = await cleanup.CleanAsync([Category()]);

        Assert.Equal(["Chrome"], r.SkippedOpen);
        Assert.Equal(400 + 500, r.FreedBytes);
        Assert.True(File.Exists(P(@"Google\Chrome\User Data\Default\Cache\Cache_Data\f_000001")));
        Assert.True(File.Exists(P(@"Google\Chrome\User Data\Profile 1\GPUCache\data_0")));
        Assert.False(File.Exists(P(@"Microsoft\Edge\User Data\Default\Cache\Cache_Data\f_1")));
    }

    [Fact]
    public async Task SimulacaoNaoApaga()
    {
        var logger = new Logger(null);
        var cleanup = new CleanupService(new Shell(logger, dryRun: true), logger, dryRun: true) { IsProcessRunning = _ => false };
        var r = await cleanup.CleanAsync([Category()]);
        Assert.True(r.Simulated);
        Assert.Equal(2400, r.FreedBytes);
        Assert.True(File.Exists(P(@"Mozilla\Firefox\Profiles\abc.default-release\cache2\entries\A1")));
    }

    [Fact]
    public void BarraDoGraficoERelativaAMaiorCategoria()
    {
        var options = CleanupService.Categories().Take(3).Select(c => new CleanupOptionViewModel(c)).ToList();
        options[0].Bytes = 500;
        options[1].Bytes = 1000;
        options[2].Bytes = 0;
        CleanupOptionViewModel.UpdateShares(options);
        Assert.Equal([0.5, 1.0, 0.0], options.Select(o => o.Share));

        foreach (var o in options) o.Bytes = 0;
        CleanupOptionViewModel.UpdateShares(options);
        Assert.All(options, o => Assert.Equal(0, o.Share));
    }
}
