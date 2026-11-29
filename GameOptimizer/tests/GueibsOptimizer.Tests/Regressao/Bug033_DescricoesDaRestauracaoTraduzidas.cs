using GueibsOptimizer.Core;
using GueibsOptimizer.Services.Tweaks;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>BUG-033: as descrições gravadas no backup (aba Restauração) só existiam em português.</summary>
[Collection("Localization")]
public class Bug033_DescricoesDaRestauracaoTraduzidas
{
    public static TheoryData<string, string> Descricoes()
    {
        var samples = new List<string>
        {
            @"Exclusão do Defender adicionada: C:\Apps\Gueibs",
            "DNS de Ethernet: 1.1.1.1, 1.0.0.1",
            "OneDrive desinstalado pelo app",
            "Game Booster: jogo.exe adicionado à lista",
            "Inicialização: tarefa Atualizador desativada",
            @"Tarefa \Microsoft\Windows\Application Experience\ProgramDataUpdater desativada",
            "Plano de energia anterior: Balanced (381b4222-f694-41f0-9685-ff5bb260df2e)",
            "Plano criado: Gueibs Optimizer Performance (aaaaaaaa-0000-4000-8000-000000000001)",
            "Recurso Recall estava: Enabled",
            "Recurso Hyper-V ativado",
            "Recurso Hyper-V desativado",
            @"HKLM\SOFTWARE\Teste\Valor removido",
        };
        samples.AddRange(PowerPlanSettings.All.Select(s => $"{s.Title} (antes: tomada 0, bateria 1)"));
        var data = new TheoryData<string, string>();
        foreach (var lang in new[] { LocalizationService.English, LocalizationService.Spanish })
            foreach (var s in samples.Distinct())
                data.Add(lang, s);
        return data;
    }

    [Theory]
    [MemberData(nameof(Descricoes))]
    public void DescricaoSaiTraduzida(string lang, string pt)
    {
        var l = LocalizationService.Instance;
        try
        {
            l.SetLanguage(lang);
            var text = LocalizationService.Tr(pt);
            Assert.NotEqual(pt, text);
            Assert.False(GueibsOptimizer.Views.ScreenshotRunner.LooksPortuguese(text), text);
            foreach (var word in new[] { "tomada", "bateria", "desativad", "adicionad", "Recurso ", "Plano " })
                Assert.DoesNotContain(word, text);
        }
        finally { l.SetLanguage(LocalizationService.Portuguese); }
    }
}
