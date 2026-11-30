using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Views;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-043: em Testes, o resultado do ping ("1.1.1.1: média 12 ms · ... · perda 0%") aparecia em português no inglês e
/// no espanhol. As traduções existiam, mas a lista ligava o texto cru ({Binding}), sem o conversor Tr.
/// A tela é renderizada de verdade com uma lista de resultados e o texto na tela é conferido.
/// </summary>
[Collection("Localization")]
public class Bug043_ResultadoDoPingTraduzido
{
    public sealed class FakeTests
    {
        public ObservableCollection<string> PingResults { get; } = [];
        public ObservableCollection<string> RouteResults { get; } = [];
    }

    public sealed class FakePage
    {
        public FakeTests Tests { get; } = new();
    }

    [Theory]
    [InlineData(LocalizationService.English, "1.1.1.1: average 12 ms · min 10 · max 15 · jitter {J} ms · loss 0%", "8.8.8.8: no response (100% loss)")]
    [InlineData(LocalizationService.Spanish, "1.1.1.1: media 12 ms · mín 10 · máx 15 · jitter {J} ms · pérdida 0%", "8.8.8.8: sin respuesta (100% de pérdida)")]
    public void ResultadoDoPingSegueOIdioma(string lang, string ok, string noReply)
    {
        var texts = new List<string>();
        Sta.Run(() =>
        {
            Sta.EnsureApp();
            LocalizationService.Instance.SetLanguage(lang);
            try
            {
                var page = new FakePage();
                page.Tests.PingResults.Add(new PingStats("1.1.1.1", 20, 20, 10, 12, 15, 1.5).Summary);
                page.Tests.PingResults.Add(new PingStats("8.8.8.8", 20, 0, 0, 0, 0, 0).Summary);
                var view = new TestsView { DataContext = page };
                view.Measure(new Size(880, 3000));
                view.Arrange(new Rect(0, 0, 880, 3000));
                view.UpdateLayout();
                texts.AddRange(Descendants(view).OfType<TextBlock>().Select(t => t.Text));
            }
            finally { LocalizationService.Instance.SetLanguage(LocalizationService.Portuguese); }
        });
        ok = ok.Replace("{J}", $"{1.5:0.0}"); // o número segue a cultura do Windows, não o idioma do app
        Assert.Contains(ok, texts);
        Assert.Contains(noReply, texts);
        Assert.DoesNotContain(texts, t => t.Contains("média") || t.Contains("sem resposta"));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
