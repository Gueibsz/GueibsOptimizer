using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests;

/// <summary>13.13: MMCSS já existia (extreme.mmcss-games). O texto agora diz o que é e o que não é documentado.</summary>
public sealed class Fase13_13_MmcssTests
{
    [Fact]
    public void JaExistiaNoExtremoComTextoHonesto()
    {
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find("extreme.mmcss-games")!;
        Assert.False(t.InBoost);
        Assert.Contains("viram 20", t.Info.Notes);
        Assert.Contains("NetworkThrottlingIndex não aparece na documentação", t.Info.Notes);
        Assert.DoesNotContain("Valores documentados", t.Info.Notes);
    }
}
