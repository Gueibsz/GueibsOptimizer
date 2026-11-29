namespace GueibsOptimizer.ViewModels;

/// <summary>
/// Página única "Testes" (mouse, monitor, velocidade e perda de pacotes). Usa o mesmo ViewModel do Overlay,
/// só com outra tela, para não duplicar a lógica dos testes.
/// </summary>
public sealed class TestsPageViewModel(OverlayTestsViewModel tests)
{
    public OverlayTestsViewModel Tests { get; } = tests;
}
