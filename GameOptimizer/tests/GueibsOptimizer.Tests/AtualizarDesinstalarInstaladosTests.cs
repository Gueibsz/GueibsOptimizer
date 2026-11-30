using System.Text;
using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>
/// Programa já instalado no catálogo: no lugar do seletor de instalação aparecem Atualizar e Desinstalar.
/// O winget é falso: nada é instalado, atualizado ou desinstalado de verdade.
/// </summary>
public class AtualizarDesinstalarInstaladosTests
{
    private sealed class WingetFake(int exitCode, string output = "") : IProcessRunner
    {
        public IReadOnlyList<string>? Args { get; private set; }

        public Task<ShellResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, Encoding? outputEncoding, CancellationToken ct)
        {
            Assert.Equal("winget.exe", fileName);
            Args = arguments;
            return Task.FromResult(new ShellResult(exitCode, output, string.Empty, false));
        }
    }

    private static (WingetService Winget, WingetFake Fake) Real(int exitCode, string output = "")
    {
        var fake = new WingetFake(exitCode, output);
        var logger = new Logger(null);
        return (new WingetService(new Shell(logger, dryRun: false, fake), logger), fake);
    }

    private static AppItemViewModel App(string id) => new(new AppItem("App " + id, id, "Utilitários", ""));

    [Fact]
    public async Task AtualizarRodaUpgradeSoDestePrograma()
    {
        var (winget, fake) = Real(0);
        var r = await winget.UpgradeAsync("7zip.7zip");
        Assert.Equal(InstallOutcome.Updated, r.Outcome);
        Assert.Equal(["upgrade", "--id", "7zip.7zip", "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"], fake.Args);
    }

    [Fact]
    public async Task DesinstalarRodaUninstallSoDestePrograma()
    {
        var (winget, fake) = Real(0);
        var r = WingetService.ClassifyUninstall("7zip.7zip", await winget.UninstallAsync("7zip.7zip"));
        Assert.Equal(InstallOutcome.Uninstalled, r.Outcome);
        Assert.Equal("uninstall", fake.Args![0]);
        Assert.Equal("7zip.7zip", fake.Args[fake.Args.ToList().IndexOf("--id") + 1]);
        Assert.Contains("-e", fake.Args);
    }

    [Fact]
    public async Task IdInvalidoNuncaViraArgumento()
    {
        var (winget, fake) = Real(0);
        Assert.Equal(InstallOutcome.Failed, (await winget.UpgradeAsync("x & del *")).Outcome);
        Assert.Equal(InstallOutcome.Failed, WingetService.ClassifyUninstall("x", await winget.UninstallAsync("x & del *")).Outcome);
        Assert.Null(fake.Args);
    }

    [Theory]
    [InlineData(0, "Successfully installed", InstallOutcome.Updated)]
    [InlineData(0, "No available upgrade found.", InstallOutcome.UpToDate)]
    [InlineData(unchecked((int)0x8A15002B), "", InstallOutcome.UpToDate)]
    [InlineData(3010, "", InstallOutcome.RebootRequired)]
    [InlineData(unchecked((int)0x8A150014), "", InstallOutcome.Failed)]
    [InlineData(unchecked((int)0x8A150101), "", InstallOutcome.Failed)]
    [InlineData(1234, "", InstallOutcome.Failed)]
    public void ResultadoDaAtualizacao(int code, string output, InstallOutcome expected)
    {
        var r = WingetService.ClassifyUpgrade("X.Y", code, output);
        Assert.Equal(expected, r.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(r.Message));
    }

    [Fact]
    public void ProgramaAbertoNaAtualizacaoPedeParaFechar()
    {
        Assert.Equal("O programa está aberto. Feche-o e tente de novo.", WingetService.ClassifyUpgrade("X.Y", unchecked((int)0x8A150101), "").Message);
        Assert.Equal("A atualização terminou com o código 0x000004D2.", WingetService.ClassifyUpgrade("X.Y", 1234, "").Message);
    }

    [Theory]
    [InlineData(0, InstallOutcome.Uninstalled)]
    [InlineData(unchecked((int)0x8A150014), InstallOutcome.Uninstalled)]
    [InlineData(3010, InstallOutcome.Uninstalled)]
    [InlineData(unchecked((int)0x8A150103), InstallOutcome.Failed)]
    [InlineData(1603, InstallOutcome.Failed)]
    public void ResultadoDaDesinstalacao(int code, InstallOutcome expected) =>
        Assert.Equal(expected, WingetService.ClassifyUninstall("X.Y", new ShellResult(code, "", "", false)).Outcome);

    [Fact]
    public async Task SimulacaoNaoAtualizaNemDesinstala()
    {
        var logger = new Logger(null);
        var fake = new WingetFake(0);
        var winget = new WingetService(new Shell(logger, dryRun: true, fake), logger);
        Assert.Equal(InstallOutcome.Simulated, (await winget.UpgradeAsync("7zip.7zip")).Outcome);
        Assert.Equal(InstallOutcome.Simulated, WingetService.ClassifyUninstall("7zip.7zip", await winget.UninstallAsync("7zip.7zip")).Outcome);
        Assert.Null(fake.Args);
    }

    [Fact]
    public void InstaladoSaiDaFilaDeInstalacao()
    {
        var apps = new[] { App("7zip.7zip"), App("Valve.Steam") };
        foreach (var a in apps) a.IsSelected = true;
        InstallAppsViewModel.MarkInstalled(apps, new HashSet<string>(["7zip.7zip"], StringComparer.OrdinalIgnoreCase));
        Assert.False(apps[0].IsSelected);
        Assert.True(apps[1].IsSelected);
    }

    [Fact]
    public void DesinstaladoVoltaASerInstalavelEFalhaMantemInstalado()
    {
        var app = App("7zip.7zip");
        app.IsInstalled = true;
        InstallAppsViewModel.ApplyActionResult(app, new InstallResult(app.WingetId, InstallOutcome.Failed, 1, "x"));
        Assert.True(app.IsInstalled);
        Assert.Equal("Falhou", app.Status);
        InstallAppsViewModel.ApplyActionResult(app, new InstallResult(app.WingetId, InstallOutcome.Updated, 0, "x"));
        Assert.True(app.IsInstalled);
        Assert.Equal("Atualizado", app.Status);
        InstallAppsViewModel.ApplyActionResult(app, new InstallResult(app.WingetId, InstallOutcome.Uninstalled, 0, "x"));
        Assert.False(app.IsInstalled);
        Assert.Equal("Desinstalado", app.Status);
    }

    [Fact]
    public void LinhaDoInstaladoTrocaOSeletorPorAtualizarEDesinstalar()
    {
        string xaml = Regressao.Repo.Read("Views", "InstallAppsView.xaml");
        Assert.Contains("IsChecked=\"{Binding IsSelected}\"", xaml);
        Assert.Contains("Visibility=\"{Binding IsInstalled, Converter={StaticResource BoolToVisibility}, ConverterParameter=invert}\"", xaml);
        Assert.Contains("DataContext.UpgradeAppCommand", xaml);
        Assert.Contains("DataContext.UninstallAppCommand", xaml);
        // "Atualizar" sozinho já é o "Refresh" das outras telas; aqui é atualizar o programa.
        Assert.Contains("{l:T 'Atualizar app'}", xaml);
    }

    [Fact]
    public void AoAbrirInstalarAppsReconheceOsInstalados()
    {
        string app = Regressao.Repo.Read("App.xaml.cs");
        Assert.Contains("OnOpen: () => _ = installApps.CheckInstalledOnOpenAsync()", app);
    }

    [Theory]
    [InlineData(LocalizationService.English, "Update app", "Uninstall")]
    [InlineData(LocalizationService.Spanish, "Actualizar app", "Desinstalar")]
    public void BotoesTraduzidos(string lang, string update, string uninstall)
    {
        var t = LocalizationService.LoadEmbedded(lang);
        Assert.Equal(update, t["Atualizar app"]);
        Assert.Equal(uninstall, t["Desinstalar"]);
    }
}

/// <summary>Renderiza a tela de verdade: linha do instalado sem seletor e com os dois botões; a outra continua com o seletor.</summary>
[Collection("Localization")]
public class AtualizarDesinstalarNaTelaTests
{
    public sealed class FakePage
    {
        public List<AppItemViewModel> View { get; } = [];
        public IReadOnlyList<string> Categories { get; } = ["Todas"];
        public bool IsBusy => false;
        public int SelectedTab { get; set; }
    }

    [Theory]
    [InlineData(LocalizationService.English, "Update app", "Uninstall")]
    [InlineData(LocalizationService.Spanish, "Actualizar app", "Desinstalar")]
    [InlineData(LocalizationService.Portuguese, "Atualizar app", "Desinstalar")]
    public void InstaladoMostraAtualizarEDesinstalar(string lang, string update, string uninstall)
    {
        var rows = new List<(bool Toggle, List<string> Buttons)>();
        Regressao.Sta.Run(() =>
        {
            Regressao.Sta.EnsureApp();
            LocalizationService.Instance.SetLanguage(lang);
            try
            {
                var page = new FakePage();
                var installed = new AppItemViewModel(new AppItem("7-Zip", "7zip.7zip", "Utilitários", "")) { IsInstalled = true };
                var notInstalled = new AppItemViewModel(new AppItem("Steam", "Valve.Steam", "Utilitários", ""));
                page.View.Add(installed);
                page.View.Add(notInstalled);
                var view = new GueibsOptimizer.Views.InstallAppsView { DataContext = page };
                view.Measure(new System.Windows.Size(1920, 1080));
                view.Arrange(new System.Windows.Rect(0, 0, 1920, 1080));
                view.UpdateLayout();
                if (Environment.GetEnvironmentVariable("GUEIBS_RENDER_DIR") is { } dir)
                {
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(1920, 1080, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(view);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using var f = System.IO.File.Create(System.IO.Path.Combine(dir, $"instalar-apps-{lang}.png"));
                    enc.Save(f);
                }
                foreach (var item in new[] { installed, notInstalled })
                {
                    var row = Descendants(view).OfType<System.Windows.Controls.Border>().First(b => b.DataContext == item);
                    var parts = Descendants(row).ToList();
                    bool toggle = Shown(parts.OfType<System.Windows.Controls.CheckBox>().Single(), row);
                    var buttons = parts.OfType<System.Windows.Controls.Button>().Where(b => Shown(b, row)).Select(b => b.Content?.ToString() ?? "").ToList();
                    rows.Add((toggle, buttons));
                }
            }
            finally { LocalizationService.Instance.SetLanguage(LocalizationService.Portuguese); }
        });
        Assert.False(rows[0].Toggle);
        Assert.Equal([update, uninstall], rows[0].Buttons);
        Assert.True(rows[1].Toggle);
        Assert.Empty(rows[1].Buttons);
    }

    /// <summary>Visível de fato dentro da linha: o elemento e tudo acima dele até a linha com Visibility=Visible (sem janela aberta, IsVisible é sempre falso).</summary>
    private static bool Shown(System.Windows.DependencyObject element, System.Windows.DependencyObject row)
    {
        for (var e = element; e is not null && e != row; e = System.Windows.Media.VisualTreeHelper.GetParent(e))
            if (e is System.Windows.UIElement u && u.Visibility != System.Windows.Visibility.Visible) return false;
        return true;
    }

    private static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
