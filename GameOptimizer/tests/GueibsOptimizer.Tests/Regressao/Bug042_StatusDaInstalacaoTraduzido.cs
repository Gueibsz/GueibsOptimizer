using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-042: em Instalar Apps, o status de cada programa ("Instalando...", "Instalado") ficava em português no inglês e no
/// espanhol. O status passa pelo conversor Tr, mas esses dois textos nunca tiveram tradução.
/// </summary>
[Collection("Localization")]
public class Bug042_StatusDaInstalacaoTraduzido
{
    public static IEnumerable<object[]> Textos()
    {
        foreach (var outcome in Enum.GetValues<InstallOutcome>())
            yield return [new InstallResult("X.Y", outcome, 0, string.Empty).OutcomeText];
        yield return ["Na fila"];
        yield return ["Instalando..."];
    }

    [Theory]
    [MemberData(nameof(Textos))]
    public void StatusDoProgramaTemTraducao(string pt)
    {
        foreach (var lang in new[] { LocalizationService.English, LocalizationService.Spanish })
        {
            var table = LocalizationService.LoadEmbedded(lang);
            Assert.True(table.TryGetValue(pt, out var v) && !string.IsNullOrWhiteSpace(v), $"{lang}: sem tradução para \"{pt}\"");
        }
    }

    [Fact]
    public void TextosDeStatusSaoOsQueOViewModelUsa()
    {
        string vm = Repo.Read("ViewModels", "InstallAppsViewModel.cs");
        Assert.Contains("\"Na fila\"", vm);
        Assert.Contains("\"Instalando...\"", vm);
    }
}
