using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>BUG-029: "NaN" e "Infinity" no CSV do PresentMon viravam frame time.</summary>
public class Bug029_PresentMonIgnoraNaNEInfinito
{
    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("1e400")]
    public void ValorNaoFinitoNaoEQuadro(string value)
    {
        var p = new PresentMonCsv();
        p.ParseLine("Application,ProcessID,MsBetweenPresents");
        Assert.Null(p.ParseLine($"game.exe,1,{value}"));
        Assert.Equal(16.5, p.ParseLine("game.exe,1,16.5"));
    }
}
