using System.Text.RegularExpressions;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-035: Debloat > Extras de privacidade: a descrição longa encostava no "Aplicado" ("...de appsAplicado"),
/// porque o painel da direita (estado e botão) não tinha margem à esquerda.
/// </summary>
public class Bug035_ExtrasDoDebloatComEspaco
{
    [Fact]
    public void PainelDoEstadoTemMargemAEsquerda()
    {
        var xaml = Repo.Read("Views", "DebloatView.xaml");
        var tag = Regex.Match(xaml, @"<StackPanel DockPanel\.Dock=""Right""[^>]*>");
        Assert.True(tag.Success, "painel do estado não encontrado");
        var margin = Regex.Match(tag.Value, @"Margin=""(\d+)");
        Assert.True(margin.Success && int.Parse(margin.Groups[1].Value) >= 12, $"sem margem à esquerda: {tag.Value}");
    }
}
