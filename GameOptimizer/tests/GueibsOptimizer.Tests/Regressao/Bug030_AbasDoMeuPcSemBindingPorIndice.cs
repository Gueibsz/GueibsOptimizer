using System.Text.RegularExpressions;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>BUG-030: as abas do Meu PC ligavam o conteúdo em PcSections[i] antes de a lista existir (erro de binding 17).</summary>
public class Bug030_AbasDoMeuPcSemBindingPorIndice
{
    [Fact]
    public void AbasNaoUsamIndiceNaColecaoCarregadaDepois() =>
        Assert.DoesNotMatch(new Regex(@"PcSections\[\d+\]"), Repo.Read("Views", "HardwareView.xaml"));

    [Fact]
    public void ViewModelExpoeAsSeteAbasComoPropriedades()
    {
        var type = typeof(GueibsOptimizer.ViewModels.HardwareViewModel);
        for (int i = 0; i < 7; i++)
            Assert.NotNull(type.GetProperty($"PcTab{i}"));
    }
}
