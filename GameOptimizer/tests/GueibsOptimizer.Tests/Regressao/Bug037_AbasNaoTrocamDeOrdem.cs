using System.Text.RegularExpressions;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-037: Hardware > Meu PC em português e espanhol: as 9 abas não cabiam numa linha e o TabPanel do WPF
/// joga a linha da aba selecionada para baixo, então "Slots de memória ... Check-up" apareciam acima de "Visão geral".
/// </summary>
public class Bug037_AbasNaoTrocamDeOrdem
{
    [Fact]
    public void ModeloDasAbasUsaWrapPanelQueMantemAOrdem()
    {
        var theme = Repo.Read("Resources", "Theme.xaml");
        var template = Regex.Match(theme, @"<ControlTemplate TargetType=""TabControl"">.*?</ControlTemplate>", RegexOptions.Singleline);
        Assert.True(template.Success, "modelo do TabControl não encontrado");
        Assert.DoesNotContain("<TabPanel", template.Value);
        Assert.Matches(new Regex(@"<WrapPanel[^>]*IsItemsHost=""True"""), template.Value);
    }
}
