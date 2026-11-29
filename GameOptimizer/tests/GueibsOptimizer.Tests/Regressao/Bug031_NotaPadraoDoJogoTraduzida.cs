using GueibsOptimizer.Core;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>BUG-031: "Apenas recomendação: {0}" traduzia o prefixo, mas não a frase padrão.</summary>
[Collection("Localization")]
public class Bug031_NotaPadraoDoJogoTraduzida
{
    [Theory]
    [InlineData(LocalizationService.English)]
    [InlineData(LocalizationService.Spanish)]
    public void FrasePadraoSaiTraduzida(string lang)
    {
        var l = LocalizationService.Instance;
        try
        {
            l.SetLanguage(lang);
            var text = LocalizationService.Tr("Apenas recomendação: o app não altera as configurações deste jogo.");
            Assert.False(GueibsOptimizer.Views.ScreenshotRunner.LooksPortuguese(text), text);
            Assert.DoesNotContain("o app não", text);
        }
        finally { l.SetLanguage(LocalizationService.Portuguese); }
    }
}
