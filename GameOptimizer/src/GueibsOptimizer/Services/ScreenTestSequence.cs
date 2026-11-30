namespace GueibsOptimizer.Services;

/// <summary>Uma tela do teste de cores: a cor (RGB) e o que procurar nela.</summary>
public sealed record ScreenTestColor(string Name, byte R, byte G, byte B, string Hint);

/// <summary>
/// Sequências do teste de tela cheia do monitor: pixels mortos ou presos e uniformidade (OLED), e vazamento de luz.
/// As cores são fixas (não seguem o tema do app): o teste precisa de preto, branco e cores puras de verdade.
/// </summary>
public sealed class ScreenTestSequence(IReadOnlyList<ScreenTestColor> colors)
{
    public static readonly IReadOnlyList<ScreenTestColor> Pixels =
    [
        new("Preto", 0, 0, 0, "Pontos acesos no preto são pixels presos."),
        new("Branco", 255, 255, 255, "Pontos escuros no branco são pixels mortos."),
        new("Vermelho", 255, 0, 0, "Pontos de outra cor são subpixels presos ou mortos."),
        new("Verde", 0, 255, 0, "Pontos de outra cor são subpixels presos ou mortos."),
        new("Azul", 0, 0, 255, "Pontos de outra cor são subpixels presos ou mortos."),
        new("Cinza escuro", 32, 32, 32, "Faixas ou manchas no cinza escuro mostram falta de uniformidade (comum em OLED)."),
        new("Cinza médio", 128, 128, 128, "Manchas mais claras ou escuras mostram falta de uniformidade ou marcas de imagem retida.")
    ];

    public static readonly IReadOnlyList<ScreenTestColor> LightBleed =
    [
        new("Preto", 0, 0, 0, "Apague a luz do quarto e use o brilho máximo. Claridade nas bordas ou nos cantos é vazamento de luz (comum em IPS e VA; não acontece em OLED).")
    ];

    public IReadOnlyList<ScreenTestColor> Colors { get; } = colors.Count > 0 ? colors : throw new ArgumentException("Sequência vazia.", nameof(colors));

    public int Index { get; private set; }

    public ScreenTestColor Current => Colors[Index];

    /// <summary>Próxima cor, voltando para a primeira depois da última.</summary>
    public ScreenTestColor Next() => Colors[Index = (Index + 1) % Colors.Count];

    public ScreenTestColor Previous() => Colors[Index = (Index - 1 + Colors.Count) % Colors.Count];
}
