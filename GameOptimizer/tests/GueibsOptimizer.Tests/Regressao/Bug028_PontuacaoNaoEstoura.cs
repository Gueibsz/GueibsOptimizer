using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>BUG-028: a pontuação estourava o int com pesos extremos e saía de 0–100.</summary>
public class Bug028_PontuacaoNaoEstoura
{
    [Theory]
    [InlineData(int.MaxValue, true, int.MaxValue, false)]
    [InlineData(int.MaxValue, true, int.MaxValue, true)]
    [InlineData(int.MaxValue, true, 1, false)]
    public void PesosGigantesFicamEntre0E100(int p1, bool a1, int p2, bool a2) =>
        Assert.InRange(ScoreCalculator.Calculate([(p1, true, a1), (p2, true, a2)]), 0, 100);

    [Fact]
    public void DoisPesosGigantesMetadeAplicadaDa50() =>
        Assert.Equal(50, ScoreCalculator.Calculate([(int.MaxValue, true, true), (int.MaxValue, true, false)]));
}
