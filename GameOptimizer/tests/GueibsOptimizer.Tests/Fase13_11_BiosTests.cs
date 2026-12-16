using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests;

/// <summary>13.11: check-up da BIOS (só parsers e regras; nada é lido do PC).</summary>
public sealed class Fase13_11_BiosTests
{
    private const string SmiOn = """
        ==============NVSMI LOG==============
        Attached GPUs                             : 1
        GPU 00000000:01:00.0
            FB Memory Usage
                Total                             : 12282 MiB
                Reserved                          : 211 MiB
            BAR1 Memory Usage
                Total                             : 16384 MiB
                Used                              : 1 MiB
                Free                              : 16383 MiB
            Conf Compute Protected Memory Usage
                Total                             : 0 MiB
        """;

    [Fact]
    public void Bar1LidoDaSecaoCerta()
    {
        Assert.Equal(16384, CheckupRules.ParseBar1MiB(SmiOn));
        Assert.Equal(256, CheckupRules.ParseBar1MiB(SmiOn.Replace("16384 MiB", "256 MiB")));
        Assert.Null(CheckupRules.ParseBar1MiB("No devices were found"));
    }

    [Fact]
    public void ReBarEEstimativaENuncaAfirmaSemDado()
    {
        Assert.Equal(CheckStatus.Ok, CheckupRules.ResizableBar(16384).Status);
        var off = CheckupRules.ResizableBar(256);
        Assert.Equal(CheckStatus.Attention, off.Status);
        Assert.Contains("Above 4G", off.HowToFix);
        Assert.True(off.HowToFix.IndexOf("CSM", StringComparison.Ordinal) < off.HowToFix.IndexOf("Above 4G", StringComparison.Ordinal));
        Assert.StartsWith("Não foi possível determinar", CheckupRules.ResizableBar(null).Detail);
        Assert.Contains("estimativa", CheckupRules.ResizableBar(256).Title);
    }

    [Theory]
    [InlineData("Current AC Power Setting Index: 0x00000000\r\nCurrent DC Power Setting Index: 0x00000002", 0)]
    [InlineData("Índice de Configuração de Energia CA Atual: 0x00000002", 2)]
    [InlineData("nada aqui", null)]
    public void PowercfgIndependeDoIdioma(string output, int? expected) => Assert.Equal(expected, CheckupRules.ParsePowerIndex(output));

    [Fact]
    public void BoostDesligadoNoPlanoEAtencao()
    {
        Assert.Equal(CheckStatus.Attention, CheckupRules.CpuBoost(0).Status);
        Assert.Equal(CheckStatus.Ok, CheckupRules.CpuBoost(2).Status);
        Assert.Equal(CheckStatus.Attention, CheckupRules.CpuBoost(null).Status);
        Assert.Contains("nunca altera a BIOS", CheckupRules.CpuBoost(0).HowToFix);
    }
}
