using System.IO;
using System.Text.RegularExpressions;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-048: as caixas de marcar do Modo Jogo saíram sem cor de texto e ficaram quase invisíveis no tema escuro
/// (o estilo padrão do CheckBox não usa a paleta do app). Toda caixa de marcar com texto usa TextBrush
/// (ou é um interruptor ToggleSwitch, que não tem texto).
/// </summary>
public sealed class Bug048_CaixaDeMarcarComTextoLegivel
{
    [Fact]
    public void TodaCaixaDeMarcarComTextoTemACorDaPaleta()
    {
        var files = Directory.GetFiles(Repo.Src("Views"), "*.xaml").Append(Repo.Src("App.xaml"));
        var bad = new List<string>();
        foreach (var f in files)
        {
            var xaml = File.ReadAllText(f);
            foreach (Match m in Regex.Matches(xaml, @"<CheckBox\b[^>]*>", RegexOptions.Singleline))
            {
                string tag = m.Value;
                if (tag.Contains("ToggleSwitch") || !tag.Contains("Content=")) continue;
                if (!tag.Contains("Foreground=")) bad.Add($"{Path.GetFileName(f)}: {tag[..Math.Min(90, tag.Length)]}");
            }
        }
        Assert.True(bad.Count == 0, "CheckBox com texto sem Foreground:\n" + string.Join("\n", bad));
    }
}
