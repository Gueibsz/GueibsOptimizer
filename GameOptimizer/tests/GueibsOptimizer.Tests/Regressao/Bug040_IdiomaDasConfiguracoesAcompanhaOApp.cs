using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.ViewModels;
using GueibsOptimizer.Views;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-040: a caixa "Idioma" das Configurações guardava o idioma da hora em que a tela foi criada. Quando o idioma mudava
/// por outro caminho (as capturas de tela passam por en, es e pt), a tela em espanhol ou português mostrava "English".
/// A caixa acompanha o idioma ativo, e acompanhar não grava nada no settings.json.
/// </summary>
[Collection("Localization")]
public sealed class Bug040_IdiomaDasConfiguracoesAcompanhaOApp : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"gueibs-bug040-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        LocalizationService.Instance.SetLanguage(LocalizationService.Portuguese);
        try { File.Delete(_path); } catch (IOException) { }
    }

    [Fact]
    public void CaixaDeIdiomaMostraOIdiomaAtivo()
    {
        var l = LocalizationService.Instance;
        l.SetLanguage(LocalizationService.English);
        var settings = new SettingsService(_path);
        string savedBefore = settings.Current.Language;
        var vm = new SettingsViewModel(settings, new ThemeService());
        Assert.Equal(LocalizationService.English, vm.SelectedLanguage);

        foreach (var lang in new[] { LocalizationService.Spanish, LocalizationService.Portuguese, LocalizationService.English })
        {
            l.SetLanguage(lang);
            Assert.Equal(lang, vm.SelectedLanguage);
        }

        // Só acompanhou: nada foi salvo.
        Assert.Equal(savedBefore, settings.Current.Language);
        Assert.False(File.Exists(_path), "acompanhar o idioma gravou o settings.json");
    }

    [Fact]
    public void EscolherNaCaixaContinuaTrocandoESalvando()
    {
        LocalizationService.Instance.SetLanguage(LocalizationService.Portuguese);
        var settings = new SettingsService(_path);
        var vm = new SettingsViewModel(settings, new ThemeService());

        vm.SelectedLanguage = LocalizationService.Spanish;

        Assert.Equal(LocalizationService.Spanish, LocalizationService.Instance.Language);
        Assert.Equal(LocalizationService.Spanish, settings.Current.Language);
        Assert.Equal(LocalizationService.Spanish, new SettingsService(_path).Current.Language);
    }
}
