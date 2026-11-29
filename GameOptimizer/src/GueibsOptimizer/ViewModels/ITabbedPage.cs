namespace GueibsOptimizer.ViewModels;

/// <summary>Página com abas: o menu lateral pode abrir direto numa aba (ex.: Hardware > Check-up).</summary>
public interface ITabbedPage
{
    int SelectedTab { get; set; }

    /// <summary>Quantidade de abas (usada pelas capturas de tela para fotografar todas).</summary>
    int TabCount => 1;
}
