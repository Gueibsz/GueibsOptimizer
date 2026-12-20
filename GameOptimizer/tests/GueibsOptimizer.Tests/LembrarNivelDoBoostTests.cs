using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>
/// O Painel lembra o último nível de desempenho escolhido: ao abrir o app de novo, ele volta selecionado. Só a escolha
/// da pessoa é salva, e lembrar nunca aplica nada nem pula confirmação. Nada aqui grava o settings.json real.
/// </summary>
public class LembrarNivelDoBoostTests
{
    [Fact]
    public async Task NivelEscolhidoVoltaSelecionadoAoAbrirDeNovo()
    {
        var settings = new AppSettings();
        var saved = new List<string?>();

        var first = Painel(settings, saved, out _);
        await first.RefreshAsync();
        first.SelectLevelCommand.Execute(first.Levels.Single(l => l.Level == PerformanceLevel.Extremo));

        Assert.Equal("Extremo", settings.LastBoostLevel);
        Assert.Equal(["Extremo"], saved);

        // "Abrir o app de novo": outro Painel com as mesmas configurações lidas do arquivo.
        var reopened = Painel(settings, saved, out _);
        await reopened.RefreshAsync();

        Assert.Equal(PerformanceLevel.Extremo, reopened.SelectedLevel?.Level);
        Assert.True(reopened.Levels.Single(l => l.Level == PerformanceLevel.Extremo).IsSelected);
    }

    [Fact]
    public async Task SemEscolhaSalva_UsaOPadraoENaoGravaNada()
    {
        var settings = new AppSettings();
        var saved = new List<string?>();

        var home = Painel(settings, saved, out _);
        await home.RefreshAsync();

        Assert.Equal(PerformanceLevel.Medio, home.SelectedLevel?.Level);
        Assert.Null(settings.LastBoostLevel);
        Assert.Empty(saved);
    }

    [Theory]
    [InlineData("Turbo")]
    [InlineData("4")]
    [InlineData("extremo")]
    [InlineData("")]
    public async Task ValorSalvoDesconhecido_EIgnorado(string value)
    {
        var settings = new AppSettings { LastBoostLevel = value };

        var home = Painel(settings, [], out _);
        await home.RefreshAsync();

        Assert.Equal(PerformanceLevel.Medio, home.SelectedLevel?.Level);
    }

    [Fact]
    public async Task EscolherDeNovoOMesmoNivel_NaoGravaDeNovo()
    {
        var settings = new AppSettings();
        var saved = new List<string?>();
        var home = Painel(settings, saved, out _);
        await home.RefreshAsync();

        var alto = home.Levels.Single(l => l.Level == PerformanceLevel.Alto);
        home.SelectLevelCommand.Execute(alto);
        home.SelectLevelCommand.Execute(alto);

        Assert.Equal(["Alto"], saved);
    }

    [Fact]
    public async Task LembrarOExtremo_NaoAplicaNemConfirmaNada()
    {
        var settings = new AppSettings { LastBoostLevel = "Extremo" };
        var home = Painel(settings, [], out var dialogs);
        await home.RefreshAsync();

        Assert.Equal(PerformanceLevel.Extremo, home.SelectedLevel?.Level);
        Assert.Equal(0, dialogs.Confirms);
    }

    private static HomeViewModel Painel(AppSettings settings, List<string?> saved, out CountingDialogs dialogs)
    {
        var logger = new Logger(null);
        var registry = new TweakRegistry([new FakeTweak("ajuste", 100)]);
        var score = new ScoreService(logger);
        var boost = new BoostService(registry, score, new FakeRestorePoints(true), logger, dryRun: true);
        dialogs = new CountingDialogs();
        var home = new HomeViewModel(registry, score, boost, dialogs, logger, dryRun: true)
        {
            SaveSettings = s => saved.Add(s.LastBoostLevel)
        };
        var shell = new Shell(logger, dryRun: true);
        home.ConfigureDashboard(new DashboardDeps(settings, new FakeRestorePoints(true),
            () => Task.FromException<RestorePointsInfo>(new NotSupportedException()),
            new CleanupService(shell, logger, dryRun: true), new MemoryCleanerService(logger, dryRun: true),
            () => { }, () => { }, () => { }));
        return home;
    }

    private sealed class CountingDialogs : IDialogService
    {
        public int Confirms { get; private set; }
        public bool Confirm(string title, string message) { Confirms++; return false; }
        public void Info(string title, string message) { }
        public void Error(string title, string message) { }
        public string? PickOpenFile(string filter) => null;
        public string? PickSaveFile(string filter, string defaultName) => null;
        public void CopyText(string text) { }
    }
}
