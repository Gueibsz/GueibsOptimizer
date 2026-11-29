using GueibsOptimizer.Core;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>BUG-027: "Características de Windows" passava da largura do menu lateral em espanhol.</summary>
public class Bug027_MenuEmEspanholNaoCorta
{
    [Fact]
    public void RecursosDoWindowsCabeNoMenuEmEspanhol()
    {
        var es = LocalizationService.LoadEmbedded(LocalizationService.Spanish);
        Assert.Contains("Recursos do Windows", NavLayout.Groups.SelectMany(g => g.Titles));
        Assert.True(es["Recursos do Windows"].Length <= Bug024_TitulosDoMenuCurtos.MaxLength, es["Recursos do Windows"]);
    }
}
