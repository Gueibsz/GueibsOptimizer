using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Games;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-051: na aba Restauração em inglês e espanhol, o desfazer de um ajuste por jogo aparecia em português
/// ("Desativar otimizações de tela cheia (jogo.exe)"). O nome é montado pelo código com o .exe do jogo, e não havia
/// modelo "{0}" de tradução para ele. Todo ajuste por jogo tem o modelo nos dois idiomas.
/// </summary>
[Collection("Localization")]
public sealed class Bug051_DesfazerDoJogoTraduzido
{
    [Fact]
    public void NomeDoDesfazerDeCadaAjustePorJogoTemTraducao()
    {
        using var key = new TestRegistryKey();
        var service = new GameProfileService(key.CreateContext(dryRun: true),
            new GameBoosterService(key.Logger, true, Path.Combine(Path.GetTempPath(), $"gueibs-bug051-{Guid.NewGuid():N}.json")));
        var game = new GameEntry("Jogo Teste", GameSource.Manual, @"C:\Jogos\Teste", @"C:\Jogos\Teste\teste.exe");
        var l = LocalizationService.Instance;
        try
        {
            foreach (var option in Enum.GetValues<GameOption>())
            {
                string pt = service.DisplayName(GameProfileService.UndoId(game, option));
                Assert.EndsWith("(teste.exe)", pt);
                foreach (var lang in new[] { "en", "es" })
                {
                    l.SetLanguage(lang);
                    string translated = LocalizationService.Tr(pt);
                    Assert.True(translated != pt, $"{lang}: sem tradução para \"{pt}\"");
                    Assert.EndsWith("(teste.exe)", translated);
                }
                l.SetLanguage(LocalizationService.Portuguese);
            }
        }
        finally { l.SetLanguage(LocalizationService.Portuguese); }
    }
}
