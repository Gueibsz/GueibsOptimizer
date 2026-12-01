using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;
using GueibsOptimizer.Tests.Fakes;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-046: o cartão do ajuste tinha os textos "Desviado" e "Reaplicar", mas nada ligava IsDrifted: um ajuste aplicado
/// pelo app e depois desfeito pelo Windows aparecia só como "Não aplicado". Agora a pontuação calcula o desvio pelo
/// estado real (IDriftAware) e o cartão o recebe em Update.
/// </summary>
[Collection("Localization")]
public sealed class Bug046_DesviadoApareceNoCartao
{
    private sealed class NoDialogs : IDialogService
    {
        public bool Confirm(string title, string message) => false;
        public void Info(string title, string message) { }
        public void Error(string title, string message) { }
        public string? PickOpenFile(string filter) => null;
        public string? PickSaveFile(string filter, string defaultName) => null;
        public void CopyText(string text) { }
    }

    [Fact]
    public async Task TarefaReativadaPeloWindowsMostraDesviadoEReaplicar()
    {
        LocalizationService.Instance.SetLanguage("pt-BR");
        using var sys = new FakeSystem();
        var tweak = sys.Tweaks.All.OfType<TelemetryTasksTweak>().Single();
        await tweak.ApplyAsync();
        var first = tweak.Tasks[0];
        sys.Tasks.Seed(first.Folder, first.Name, true); // o Windows religou uma tarefa

        var state = new ScoreService(new Logger(null)).Evaluate([tweak]).States.Single();
        Assert.True(state.Drifted);

        var card = new TweakItemViewModel(tweak, new NoDialogs(), new Logger(null));
        card.Update(state);
        Assert.True(card.IsDrifted);
        Assert.Equal("Desviado", card.StatusText);
        Assert.Equal("Reaplicar", card.ApplyText);
    }

    [Fact]
    public void AjusteNuncaAplicadoNaoMostraDesviado()
    {
        using var sys = new FakeSystem();
        var tweak = sys.Tweaks.All.OfType<TelemetryTasksTweak>().Single();
        var state = new ScoreService(new Logger(null)).Evaluate([tweak]).States.Single();
        Assert.False(state.Drifted);
    }
}
