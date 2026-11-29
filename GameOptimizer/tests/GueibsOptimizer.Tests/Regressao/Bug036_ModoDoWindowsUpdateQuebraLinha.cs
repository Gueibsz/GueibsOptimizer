using System.Text.RegularExpressions;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-036: Windows Update em espanhol: o modo atual ("En pausa hasta ... recomendado: Predeterminado o Solo se")
/// era cortado na borda do cartão, porque o texto não quebrava linha.
/// </summary>
public class Bug036_ModoDoWindowsUpdateQuebraLinha
{
    [Fact]
    public void TextoDoModoAtualQuebraLinha()
    {
        var xaml = Repo.Read("Views", "WindowsUpdateView.xaml");
        var tag = Regex.Match(xaml, @"<TextBlock[^>]*AutomationProperties\.Name=""Modo atual do Windows Update""[^>]*>");
        Assert.True(tag.Success, "texto do modo atual não encontrado");
        Assert.Contains("TextWrapping=\"Wrap\"", tag.Value);
    }
}
