using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GueibsOptimizer.Core;
using GueibsOptimizer.ViewModels;
using GueibsOptimizer.Views;
using GueibsOptimizer.Views.Controls;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-057: o nome acessível do anel do Meu PC era um MultiBinding (StringFormat) com outro MultiBinding (Tr) dentro, o que
/// o WPF recusa. O erro só aparecia quando um card tinha anéis (dados reais), então a tela vazia passava; cada amostra dos
/// sensores repetia o erro e cada aviso abria outro dentro dele até estourar a pilha. Aqui o card é renderizado com anéis,
/// e o aviso de erro da interface não abre um dentro do outro.
/// </summary>
[Collection("Localization")]
public class Bug057_CardDoMeuPcComAneisRenderiza
{
    [Fact]
    public void CardComAneisRenderizaSemErro()
    {
        int rings = 0;
        Sta.Run(() =>
        {
            Sta.EnsureApp();
            var view = new HardwareView();
            var template = (DataTemplate)view.Resources["MyPcCardTemplate"];
            var card = new MyPcCard("Processador", "IconCpu");
            var page = new MyPcPage("CPU Teste") { History = new GueibsOptimizer.Services.SampleRing(60), Sticks = 2 };
            page.Rings.Add(new LiveRing("uso", RingKind.Percent));
            page.Rings.Add(new LiveRing("temp.", RingKind.Temperature));
            page.Rings[0].Set(40f);
            page.Lines.Add(new MyPcLine("Núcleos / threads", "8 / 16"));
            card.SetPages([page]);
            var host = new ContentPresenter { Content = card, ContentTemplate = template };
            host.Measure(new Size(400, 800));
            host.Arrange(new Rect(0, 0, 400, 800));
            host.UpdateLayout();
            foreach (var ring in Bug041Descendants(host).OfType<ReadingRing>())
            {
                rings++;
                Assert.True(ring.RenderSize.Width <= ring.Width, $"{ring.RenderSize.Width} > {ring.Width}: o anel não pode pedir mais que a largura dada (seria recortado)");
                Assert.False(string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(ring)), "anel sem nome acessível");
            }
        });
        Assert.Equal(2, rings);
    }

    [Fact]
    public void AvisoDeErroNaoAbreDentroDeOutro()
    {
        var gate = new UiErrorGate();
        int shown = 0;
        bool nested = true;
        gate.TryShow(() =>
        {
            shown++;
            nested = gate.TryShow(() => shown++);
        });
        Assert.Equal(1, shown);
        Assert.False(nested);
        Assert.True(gate.TryShow(() => shown++));
        Assert.Equal(2, shown);
    }

    private static IEnumerable<DependencyObject> Bug041Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Bug041Descendants(child)) yield return d;
        }
    }
}
