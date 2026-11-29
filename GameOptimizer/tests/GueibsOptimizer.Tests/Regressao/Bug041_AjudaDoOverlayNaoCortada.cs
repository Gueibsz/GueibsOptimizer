using System.Windows;
using System.Windows.Media;
using GueibsOptimizer.Core;
using GueibsOptimizer.Views;
using GueibsOptimizer.Views.Controls;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-041: na tela Overlay em espanhol e português, o botão de ajuda (i) depois de "Modo edição (arrastar)" ficava fora
/// do cartão e era cortado: a linha era um StackPanel horizontal, que não quebra quando o texto traduzido é mais longo.
/// A tela é renderizada de verdade (STA, recursos do App.xaml) na largura mínima e na padrão da janela.
/// </summary>
[Collection("Localization")]
public class Bug041_AjudaDoOverlayNaoCortada
{
    // Largura da página com a janela no mínimo (900) e no tamanho padrão (1100), descontado o menu lateral.
    [Theory]
    [InlineData(LocalizationService.Portuguese, 690)]
    [InlineData(LocalizationService.Spanish, 690)]
    [InlineData(LocalizationService.English, 690)]
    [InlineData(LocalizationService.Portuguese, 880)]
    [InlineData(LocalizationService.Spanish, 880)]
    [InlineData(LocalizationService.English, 880)]
    public void BotoesDeAjudaCabemNoPainelOndeEstao(string lang, double width)
    {
        var cut = new List<string>();
        int found = 0;
        Sta.Run(() =>
        {
            Sta.EnsureApp();
            LocalizationService.Instance.SetLanguage(lang);
            try
            {
                var view = new OverlayTestsView();
                view.Measure(new Size(width, 2000));
                view.Arrange(new Rect(0, 0, width, 2000));
                view.UpdateLayout();
                foreach (var info in Descendants(view).OfType<InfoButton>())
                {
                    found++;
                    if (CutBy(info, view) is { } why) cut.Add(why);
                }
            }
            finally { LocalizationService.Instance.SetLanguage(LocalizationService.Portuguese); }
        });
        Assert.True(found >= 2, $"só {found} botões de ajuda encontrados");
        Assert.Empty(cut);
    }

    /// <summary>Mesma conferência em todas as telas do app, na largura padrão da página.</summary>
    [Theory]
    [InlineData(LocalizationService.Portuguese)]
    [InlineData(LocalizationService.Spanish)]
    [InlineData(LocalizationService.English)]
    public void NenhumaTelaCortaBotaoDeAjuda(string lang)
    {
        var cut = new List<string>();
        int found = 0;
        Sta.Run(() =>
        {
            Sta.EnsureApp();
            LocalizationService.Instance.SetLanguage(lang);
            try
            {
                var types = typeof(App).Assembly.GetTypes()
                    .Where(t => t is { IsAbstract: false, IsPublic: true } && typeof(System.Windows.Controls.UserControl).IsAssignableFrom(t)
                                && t.Namespace == "GueibsOptimizer.Views" && t.GetConstructor(Type.EmptyTypes) is not null)
                    .OrderBy(t => t.Name);
                foreach (var type in types)
                {
                    var view = (FrameworkElement)Activator.CreateInstance(type)!;
                    view.Measure(new Size(880, 3000));
                    view.Arrange(new Rect(0, 0, 880, 3000));
                    view.UpdateLayout();
                    foreach (var info in Descendants(view).OfType<InfoButton>())
                    {
                        found++;
                        if (CutBy(info, view) is { } why) cut.Add($"{type.Name}: {why}");
                    }
                }
            }
            finally { LocalizationService.Instance.SetLanguage(LocalizationService.Portuguese); }
        });
        Assert.True(found >= 30, $"só {found} botões de ajuda encontrados em todas as telas");
        Assert.Empty(cut);
    }

    /// <summary>
    /// Painel que recebe menos espaço do que pediu é arrumado no tamanho pedido e cortado pelo de cima: o botão tem que
    /// caber em todos os ancestrais até a página.
    /// </summary>
    private static string? CutBy(InfoButton info, FrameworkElement view)
    {
        for (var a = VisualTreeHelper.GetParent(info); a is not null; a = VisualTreeHelper.GetParent(a))
        {
            if (a is not FrameworkElement ancestor) continue;
            var box = info.TransformToAncestor(ancestor).TransformBounds(new Rect(0, 0, info.ActualWidth, info.ActualHeight));
            if (box.Right > ancestor.ActualWidth + 0.5)
                return $"ajuda \"{info.Title}\": termina em {box.Right:0} px dentro de {ancestor.GetType().Name} de {ancestor.ActualWidth:0} px";
            if (ReferenceEquals(ancestor, view)) break;
        }
        return null;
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

/// <summary>Roda código de WPF numa thread STA com os recursos do App.xaml carregados.</summary>
internal static class Sta
{
    public static void Run(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    public static void EnsureApp()
    {
        if (Application.Current is not null) return;
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
    }
}
