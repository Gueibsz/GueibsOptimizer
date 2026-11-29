using System.Text.RegularExpressions;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-034: na Formatação guiada (Instalar Apps), a lista de perfis mostrava "Competitivo", "Equilibrado" e "Economia"
/// em português nas telas em inglês. A tela Perfis traduzia o nome; a lista do assistente ligava o texto cru.
/// </summary>
public class Bug034_PerfisDaFormatacaoTraduzidos
{
    [Fact]
    public void ListaDePerfisDoAssistentePassaPeloTradutor()
    {
        var xaml = Repo.Read("Views", "InstallAppsView.xaml");
        var start = xaml.IndexOf("ItemsSource=\"{Binding ProfileNames}\"", StringComparison.Ordinal);
        Assert.True(start > 0, "lista de perfis do assistente não encontrada");
        var end = xaml.IndexOf("</ListBox>", start, StringComparison.Ordinal);
        var block = xaml[start..end];
        Assert.DoesNotMatch(new Regex(@"<TextBlock Text=""\{Binding\}"""), block);
        Assert.Contains("Converter=\"{StaticResource Tr}\"", block);
    }

    [Theory]
    [InlineData("Competitivo")]
    [InlineData("Equilibrado")]
    [InlineData("Economia")]
    public void NomesDosPerfisPadraoTemTraducao(string name) => Repo.AssertTranslated(name);
}
