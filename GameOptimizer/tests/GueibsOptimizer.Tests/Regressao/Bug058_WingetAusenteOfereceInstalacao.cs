using System.Text;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-058: num Windows 10 recém-formatado o winget não existia, e o Instalar Apps só dizia "winget não encontrado" e
/// mandava a pessoa para a Microsoft Store. Agora a tela oferece instalar o Instalador de Aplicativo em um clique (pacote
/// oficial da Microsoft, assinatura conferida) e só cai na Store se a instalação direta falhar.
/// Nada aqui toca o Windows real: o winget é um processo falso e a instalação é um fake.
/// </summary>
public sealed class Bug058_WingetAusenteOfereceInstalacao
{
    [Fact]
    public async Task SemWinget_OfereceInstalarEmUmClique_EInstala()
    {
        var runner = new WingetRunner(availableAfterInstall: true);
        var installer = new FakeInstaller(new AppInstallerResult(true, AppInstallerInstaller.MsgInstalled)) { OnInstall = () => runner.Installed = true };
        var dialogs = new Dialogs(true);
        var bootstrap = NewBootstrap(runner, installer, dialogs, out var store);

        Assert.True(await bootstrap.EnsureAsync());
        Assert.Equal(1, installer.Calls);
        Assert.Equal(0, store.Count);
        var (title, message) = Assert.Single(dialogs.Confirms);
        Assert.Equal(WingetBootstrap.Title, title);
        Assert.Contains("Posso instalar agora o Instalador de Aplicativo", message);
    }

    [Fact]
    public async Task ComWinget_NaoPerguntaNada()
    {
        var runner = new WingetRunner(availableAfterInstall: true) { Installed = true };
        var installer = new FakeInstaller(new AppInstallerResult(true, AppInstallerInstaller.MsgInstalled));
        var dialogs = new Dialogs();

        Assert.True(await NewBootstrap(runner, installer, dialogs, out _).EnsureAsync());
        Assert.Empty(dialogs.Confirms);
        Assert.Equal(0, installer.Calls);
    }

    [Fact]
    public async Task PessoaRecusa_NadaEInstalado()
    {
        var installer = new FakeInstaller(new AppInstallerResult(true, AppInstallerInstaller.MsgInstalled));
        var dialogs = new Dialogs(false);

        Assert.False(await NewBootstrap(new WingetRunner(true), installer, dialogs, out var store).EnsureAsync());
        Assert.Equal(0, installer.Calls);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task InstalacaoFalha_OfereceAStoreComoSegundaOpcao()
    {
        var installer = new FakeInstaller(new AppInstallerResult(false, AppInstallerInstaller.MsgBadSignature));
        var dialogs = new Dialogs(true, true);

        Assert.False(await NewBootstrap(new WingetRunner(true), installer, dialogs, out var store).EnsureAsync());
        Assert.Equal(1, store.Count);
        Assert.Contains(AppInstallerInstaller.MsgBadSignature, dialogs.Confirms[1].Message);
        Assert.Contains(WingetBootstrap.AskStore, dialogs.Confirms[1].Message);
    }

    [Fact]
    public async Task InstaladoMasWingetAindaNaoResponde_PedeParaReabrir()
    {
        var installer = new FakeInstaller(new AppInstallerResult(true, AppInstallerInstaller.MsgInstalled));
        var dialogs = new Dialogs(true);

        Assert.False(await NewBootstrap(new WingetRunner(availableAfterInstall: false), installer, dialogs, out var store).EnsureAsync());
        Assert.Equal(WingetBootstrap.InstalledButNotVisible, Assert.Single(dialogs.Infos).Message);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task Simulacao_DizOQueSeriaFeito()
    {
        var installer = new AppInstallerInstaller(new Logger(null), new Shell(new Logger(null), dryRun: true, new WingetRunner(true)), dryRun: true);
        var result = await installer.InstallAsync();

        Assert.True(result.Simulated);
        Assert.Contains("seria", result.Message);

        var dialogs = new Dialogs(true);
        Assert.False(await NewBootstrap(new WingetRunner(true), installer, dialogs, out var store).EnsureAsync());
        Assert.Contains("seria", Assert.Single(dialogs.Infos).Message);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void SoAceitaOPacoteDaReleaseOficial()
    {
        const string prefix = AppInstallerInstaller.AllowedPrefix + "v1.30.320/";
        string official = $$"""
            {"tag_name":"v1.30.320","prerelease":false,"assets":[
              {"name":"DesktopAppInstaller_Dependencies.zip","browser_download_url":"{{prefix}}DesktopAppInstaller_Dependencies.zip"},
              {"name":"Microsoft.DesktopAppInstaller_8wekyb3d8bbwe.msixbundle","browser_download_url":"{{prefix}}Microsoft.DesktopAppInstaller_8wekyb3d8bbwe.msixbundle"}]}
            """;
        var asset = AppInstallerInstaller.SelectBundle(official);
        Assert.NotNull(asset);
        Assert.Equal("v1.30.320", asset.Tag);
        Assert.Equal(prefix + "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe.msixbundle", asset.Url);
        Assert.Equal(prefix + "DesktopAppInstaller_Dependencies.zip", asset.DependenciesUrl);

        string otherHost = """
            {"tag_name":"v1.30.320","assets":[
              {"name":"Microsoft.DesktopAppInstaller_8wekyb3d8bbwe.msixbundle","browser_download_url":"https://example.com/Microsoft.DesktopAppInstaller_8wekyb3d8bbwe.msixbundle"}]}
            """;
        Assert.Null(AppInstallerInstaller.SelectBundle(otherHost));

        string preRelease = official.Replace("\"prerelease\":false", "\"prerelease\":true", StringComparison.Ordinal);
        Assert.Null(AppInstallerInstaller.SelectBundle(preRelease));
    }

    [Theory]
    [InlineData("CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US", true)]
    [InlineData("CN=Microsoft Corporation, O=Microsoft Corporation Ltd, C=US", false)]
    [InlineData("CN=Microsoft Corporation, O=Outra Empresa, C=US", false)]
    [InlineData("O=Microsoft Corporation Fake", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void AssinaturaTemQueSerDaMicrosoft(string? signer, bool expected) =>
        Assert.Equal(expected, AppInstallerInstaller.IsMicrosoftSigner(signer));

    [Fact]
    public void DoZipDeDependencias_SoEntraPacoteX64()
    {
        var picked = AppInstallerInstaller.SelectDependencyEntries(
        [
            "x64/Microsoft.VCLibs.140.00_14.0.33519.0_x64.appx",
            "x64/Microsoft.WindowsAppRuntime.1.8_8000.616.304.0_x64.msix",
            "x86/Microsoft.VCLibs.140.00_14.0.33519.0_x86.appx",
            "arm64/Microsoft.VCLibs.140.00_14.0.33519.0_arm64.appx",
            "x64/LEIA.txt",
            "Microsoft.Solto_x64.appx",
            "x64/"
        ]);
        Assert.Equal(
        [
            "x64/Microsoft.VCLibs.140.00_14.0.33519.0_x64.appx",
            "x64/Microsoft.WindowsAppRuntime.1.8_8000.616.304.0_x64.msix"
        ], picked);
    }

    [Fact]
    public void ScriptDeInstalacao_UsaPsQuoteEDependencias()
    {
        string script = AppInstallerInstaller.AddPackageScript(@"C:\Dados\App’s\pacote.msixbundle", [@"C:\d\a.appx", @"C:\d\b.msix"]);

        Assert.StartsWith("$ProgressPreference = 'SilentlyContinue'", script);
        Assert.Contains(@"-Path 'C:\Dados\App’’s\pacote.msixbundle'", script);
        Assert.Contains(@"-DependencyPath @('C:\d\a.appx', 'C:\d\b.msix')", script);
        Assert.EndsWith("-ErrorAction Stop", script);
        Assert.DoesNotContain("-DependencyPath", AppInstallerInstaller.AddPackageScript(@"C:\p.msixbundle", []));
    }

    private static WingetBootstrap NewBootstrap(WingetRunner runner, IWingetBootstrapper installer, Dialogs dialogs, out Counter store)
    {
        var logger = new Logger(null);
        var opened = new Counter();
        store = opened;
        return new WingetBootstrap(new WingetService(new Shell(logger, dryRun: false, runner), logger), installer, dialogs, logger)
        {
            OpenStore = () => opened.Count++
        };
    }

    /// <summary>Quantas vezes a página da Store seria aberta.</summary>
    private sealed class Counter
    {
        public int Count { get; set; }
    }

    /// <summary>winget.exe falso: não responde até a "instalação"; depois responde só se availableAfterInstall.</summary>
    private sealed class WingetRunner(bool availableAfterInstall) : IProcessRunner
    {
        public bool Installed { get; set; }

        public Task<ShellResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, Encoding? outputEncoding, CancellationToken ct) =>
            Task.FromResult(fileName == "winget.exe" && Installed && availableAfterInstall
                ? new ShellResult(0, "v1.30.320", string.Empty, false)
                : new ShellResult(-1, string.Empty, "não encontrado", false));
    }

    private sealed class FakeInstaller(AppInstallerResult result) : IWingetBootstrapper
    {
        public int Calls { get; private set; }
        public Action? OnInstall { get; init; }

        public Task<AppInstallerResult> InstallAsync(CancellationToken ct = default)
        {
            Calls++;
            OnInstall?.Invoke();
            return Task.FromResult(result);
        }
    }

    private sealed class Dialogs(params bool[] answers) : IDialogService
    {
        private int _next;
        public List<(string Title, string Message)> Confirms { get; } = [];
        public List<(string Title, string Message)> Infos { get; } = [];

        public bool Confirm(string title, string message)
        {
            Confirms.Add((title, message));
            return _next < answers.Length && answers[_next++];
        }

        public void Info(string title, string message) => Infos.Add((title, message));
        public void Error(string title, string message) => Infos.Add((title, message));
        public string? PickOpenFile(string filter) => null;
        public string? PickSaveFile(string filter, string defaultName) => null;
        public void CopyText(string text) { }
    }
}
