using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-039: a limpeza de temporários apagava qualquer arquivo de %TEMP% que não estivesse travado, inclusive os criados
/// segundos antes por um programa aberto (instalador no meio da extração, pasta de trabalho de outro app). No teste real
/// ela apagou a pasta de trabalho de um programa em execução. Arquivo e pasta recentes ficam; só o antigo sai.
/// </summary>
public sealed class Bug039_LimpezaPoupaTemporariosRecentes : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"gueibs-bug039-{Guid.NewGuid():N}");
    private readonly string _old, _fresh, _freshDir;

    public Bug039_LimpezaPoupaTemporariosRecentes()
    {
        Directory.CreateDirectory(_root);
        _old = Path.Combine(_root, "antigo.tmp");
        File.WriteAllBytes(_old, new byte[300]);
        File.SetLastWriteTimeUtc(_old, DateTime.UtcNow.AddDays(-3));
        File.SetCreationTimeUtc(_old, DateTime.UtcNow.AddDays(-3));
        _freshDir = Path.Combine(_root, "programa-aberto");
        Directory.CreateDirectory(_freshDir);
        _fresh = Path.Combine(_freshDir, "trabalho.json");
        File.WriteAllBytes(_fresh, new byte[700]);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static CleanupCategory Temp(CleanupKind kind, string root) =>
        CleanupService.Categories().First(c => c.Kind == kind) with { Paths = [root] };

    [Theory]
    [InlineData(CleanupKind.UserTemp)]
    [InlineData(CleanupKind.WindowsTemp)]
    public async Task LimpezaRealApagaSoOAntigo(CleanupKind kind)
    {
        var service = new CleanupService(new Shell(new Logger(null), dryRun: true), new Logger(null), dryRun: false);
        var r = await service.CleanAsync([Temp(kind, _root)]);

        Assert.False(File.Exists(_old), "o temporário antigo deveria ter sido apagado");
        Assert.True(File.Exists(_fresh), "apagou um arquivo criado agora por um programa aberto");
        Assert.True(Directory.Exists(_freshDir), "apagou a pasta recente de um programa aberto");
        Assert.Equal(300, r.FreedBytes);
        Assert.Equal(1, r.DeletedFiles);
    }

    [Theory]
    [InlineData(CleanupKind.UserTemp)]
    [InlineData(CleanupKind.WindowsTemp)]
    public void EstimativaContaSoOQueSeraApagado(CleanupKind kind)
    {
        var e = CleanupService.Estimate(Temp(kind, _root));
        Assert.Equal(300, e.Bytes);
        Assert.Equal(1, e.Files);
    }

    [Fact]
    public void PastasTemporariasTemIdadeMinimaDeUmDia()
    {
        foreach (var kind in new[] { CleanupKind.UserTemp, CleanupKind.WindowsTemp })
            Assert.True(CleanupService.Categories().First(c => c.Kind == kind).MinAge >= TimeSpan.FromHours(24), $"{kind} sem idade mínima");
    }
}
