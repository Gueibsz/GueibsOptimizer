using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests;

/// <summary>13.10: limpeza de temporários já existia (Manutenção > Limpeza). Confere que continua com a regra das 24 h (BUG-039).</summary>
public sealed class Fase13_10_TemporariosTests
{
    [Theory]
    [InlineData(CleanupKind.UserTemp)]
    [InlineData(CleanupKind.WindowsTemp)]
    public void TemporariosJaExistemEPoupamOsRecentes(CleanupKind kind)
    {
        var c = CleanupService.Categories().Single(x => x.Kind == kind);
        Assert.Equal(TimeSpan.FromHours(24), c.MinAge);
    }
}
