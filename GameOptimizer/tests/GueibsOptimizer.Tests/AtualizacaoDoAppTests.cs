using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.ViewModels;
using GueibsOptimizer.Views;

namespace GueibsOptimizer.Tests;

/// <summary>
/// Configurações > Atualização do app: procura a última release no GitHub, confere o SHA-256 e roda o instalador em modo
/// silencioso. Nada aqui fala com a internet nem roda instalador: o GitHub, o download e o Process.Start são trocados.
/// </summary>
public sealed class AtualizacaoDoAppTests : IDisposable
{
    private const string Prefix = "https://github.com/Gueibsz/GueibsOptimizer/releases/download/";
    private static readonly byte[] SetupBytes = Encoding.UTF8.GetBytes("instalador de teste");
    private static readonly string SetupHash = Convert.ToHexString(SHA256.HashData(SetupBytes)).ToLowerInvariant();

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"gueibs-update-{Guid.NewGuid():N}");
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"gueibs-update-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        try { File.Delete(_settingsPath); } catch (IOException) { }
    }

    private static string Json(string tag = "v2.8", string version = "2.8", string prefix = Prefix, bool prerelease = false,
        bool withSha = true, string? digest = null) =>
        $$"""
        {"tag_name":"{{tag}}","draft":false,"prerelease":{{(prerelease ? "true" : "false")}},"assets":[
          {"name":"GueibsOptimizer-Setup-{{version}}.exe","browser_download_url":"{{prefix}}{{tag}}/GueibsOptimizer-Setup-{{version}}.exe"{{(digest is null ? "" : $",\"digest\":\"sha256:{digest}\"")}}}
          {{(withSha ? $",{{\"name\":\"GueibsOptimizer-Setup-{version}.exe.sha256\",\"browser_download_url\":\"{prefix}{tag}/GueibsOptimizer-Setup-{version}.exe.sha256\"}}" : "")}}
        ]}
        """;

    private UpdateService Service(string json, Version current, bool dryRun = false, string? sha = null,
        byte[]? download = null, List<ProcessStartInfo>? started = null, bool startOk = true) =>
        new(new Logger(null), dryRun)
        {
            Current = current,
            DownloadDirectory = _dir,
            FetchLatestJson = _ => Task.FromResult(json),
            FetchText = (_, _) => Task.FromResult(sha ?? $"{SetupHash}  GueibsOptimizer-Setup-2.8.exe"),
            DownloadFile = (_, path, _, _) => File.WriteAllBytesAsync(path, download ?? SetupBytes),
            StartProcess = psi => { started?.Add(psi); return startOk; }
        };

    [Fact]
    public void EscolheOInstaladorEOSha256DoRepositorioOficial()
    {
        var r = UpdateService.SelectRelease(Json(digest: SetupHash))!;
        Assert.Equal(new Version(2, 8, 0, 0), r.Version);
        Assert.Equal("GueibsOptimizer-Setup-2.8.exe", r.SetupName);
        Assert.Equal(Prefix + "v2.8/GueibsOptimizer-Setup-2.8.exe", r.SetupUrl);
        Assert.Equal(Prefix + "v2.8/GueibsOptimizer-Setup-2.8.exe.sha256", r.ShaUrl);
        Assert.Equal(SetupHash, r.ApiDigest);
    }

    [Fact]
    public void RecusaOutroRepositorioPreLancamentoSemSha256EVersaoTrocada()
    {
        Assert.Null(UpdateService.SelectRelease(Json(prefix: "https://github.com/Outro/GueibsOptimizer/releases/download/")));
        Assert.Null(UpdateService.SelectRelease(Json(prerelease: true)));
        Assert.Null(UpdateService.SelectRelease(Json(withSha: false)));
        // O instalador precisa ser da mesma versão da tag.
        Assert.Null(UpdateService.SelectRelease(Json(tag: "v2.9", version: "2.8")));
        Assert.Null(UpdateService.SelectRelease(Json(tag: "ultima")));
        Assert.False(UpdateService.IsOfficialUrl(Prefix + "v2.8/../../x/GueibsOptimizer-Setup-2.8.exe", "GueibsOptimizer-Setup-2.8.exe"));
    }

    [Theory]
    [InlineData("v2.8", "2.7", true)]
    [InlineData("v2.7", "2.7", false)]
    [InlineData("2.7.0", "2.7", false)]
    [InlineData("v2.10", "2.9", true)]
    [InlineData("v2.6", "2.7", false)]
    public void ComparaVersoes(string tag, string current, bool newer)
    {
        var v = UpdateService.ParseTag(tag)!;
        Assert.Equal(newer, v > UpdateService.Normalize(Version.Parse(current)));
    }

    [Fact]
    public void LeOArquivoSha256DoRelease()
    {
        Assert.Equal(SetupHash, UpdateService.ParseShaFile($"{SetupHash.ToUpperInvariant()}  GueibsOptimizer-Setup-2.8.exe\r\n", "GueibsOptimizer-Setup-2.8.exe"));
        Assert.Equal(SetupHash, UpdateService.ParseShaFile(SetupHash, "GueibsOptimizer-Setup-2.8.exe"));
        Assert.Null(UpdateService.ParseShaFile($"{SetupHash}  Outro.exe", "GueibsOptimizer-Setup-2.8.exe"));
        Assert.Null(UpdateService.ParseShaFile("abc  GueibsOptimizer-Setup-2.8.exe", "GueibsOptimizer-Setup-2.8.exe"));
        Assert.Null(UpdateService.ParseShaFile("", "GueibsOptimizer-Setup-2.8.exe"));
    }

    [Fact]
    public async Task DizSeHaVersaoNovaOuSeJaEstaAtualizado()
    {
        var newer = await Service(Json(), new Version(2, 7, 0, 0)).CheckAsync();
        Assert.Equal(UpdateCheckOutcome.UpdateAvailable, newer.Outcome);
        Assert.Equal("Versão 2.8 disponível (você tem a 2.7).", newer.Message);

        var same = await Service(Json(), new Version(2, 8, 0, 0)).CheckAsync();
        Assert.Equal(UpdateCheckOutcome.UpToDate, same.Outcome);
        Assert.Equal("Você já tem a versão mais recente (2.8).", same.Message);

        var offline = new UpdateService(new Logger(null), false) { FetchLatestJson = _ => throw new HttpRequestException("sem rede") };
        Assert.Equal(UpdateCheckOutcome.Failed, (await offline.CheckAsync()).Outcome);
        Assert.Equal(UpdateCheckOutcome.Failed, (await Service("{ nada", new Version(2, 7)).CheckAsync()).Outcome);
    }

    [Fact]
    public async Task SoEntregaOInstaladorSeOSha256Bater()
    {
        var release = UpdateService.SelectRelease(Json())!;
        string path = (await Service(Json(), new Version(2, 7)).DownloadAsync(release, null))!;
        Assert.Equal(Path.Combine(_dir, "GueibsOptimizer-Setup-2.8.exe"), path);
        Assert.Equal(SetupBytes, File.ReadAllBytes(path));

        // Arquivo adulterado: apagado e nada é entregue para rodar.
        var bad = Service(Json(), new Version(2, 7), download: Encoding.UTF8.GetBytes("adulterado"));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => bad.DownloadAsync(release, null));
        Assert.Contains("não confere", ex.Message);
        Assert.Empty(Directory.GetFiles(_dir));

        // O .sha256 diz uma coisa e o GitHub outra: para antes de baixar.
        var other = UpdateService.SelectRelease(Json(digest: new string('0', 64)))!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(Json(), new Version(2, 7)).DownloadAsync(other, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(Json(), new Version(2, 7), sha: "lixo").DownloadAsync(release, null));
    }

    [Fact]
    public void InstaladorRodaSilenciosoComArgumentList()
    {
        var started = new List<ProcessStartInfo>();
        var svc = Service(Json(), new Version(2, 7), started: started);
        Assert.True(svc.StartInstaller(@"C:\x\GueibsOptimizer-Setup-2.8.exe"));
        var psi = Assert.Single(started);
        Assert.False(psi.UseShellExecute);
        Assert.Equal(string.Empty, psi.Arguments);
        Assert.Equal(UpdateService.SilentArguments, psi.ArgumentList);
        Assert.Contains("/RELAUNCH=1", psi.ArgumentList);

        var dry = Service(Json(), new Version(2, 7), dryRun: true, started: started);
        Assert.False(dry.StartInstaller(@"C:\x\GueibsOptimizer-Setup-2.8.exe"));
        Assert.Single(started);
    }

    private sealed class Dialogs(bool answer) : IDialogService
    {
        public List<string> Asked { get; } = [];
        public bool Confirm(string title, string message) { Asked.Add(message); return answer; }
        public void Info(string title, string message) { }
        public void Error(string title, string message) { }
        public string? PickOpenFile(string filter) => null;
        public string? PickSaveFile(string filter, string defaultName) => null;
        public void CopyText(string text) { }
    }

    private SettingsViewModel Vm(UpdateService svc, IDialogService dialogs, List<string> events, bool dryRun = false) =>
        new(new SettingsService(_settingsPath), new ThemeService())
        {
            Updates = svc,
            Dialogs = dialogs,
            DryRun = dryRun,
            BeforeInstallerStarts = () => events.Add("solta-mutex"),
            InstallerFailed = () => events.Add("pega-mutex"),
            ExitForUpdate = () => events.Add("fecha")
        };

    [Fact]
    public async Task BotaoPerguntaBaixaConfereRodaEFechaOApp()
    {
        var events = new List<string>();
        var started = new List<ProcessStartInfo>();
        var dialogs = new Dialogs(true);
        var vm = Vm(Service(Json(), new Version(2, 7), started: started), dialogs, events);
        Assert.Equal("Versão instalada: 2.7", vm.InstalledVersionText);

        await vm.CheckForUpdatesCommand.ExecuteAsync(null);

        Assert.Single(dialogs.Asked);
        Assert.StartsWith("Baixar e instalar a versão 2.8?", dialogs.Asked[0]);
        Assert.Equal(Path.Combine(_dir, "GueibsOptimizer-Setup-2.8.exe"), Assert.Single(started).FileName);
        // Solta o mutex antes do instalador e só fecha depois que ele abriu.
        Assert.Equal(["solta-mutex", "fecha"], events);
        Assert.Equal("Instalando a versão 2.8: o app vai fechar e abrir de novo sozinho.", vm.UpdateStatus);
        Assert.False(vm.IsUpdating);
    }

    [Fact]
    public async Task SemConfirmarSemVersaoNovaOuComFalhaOAppContinuaAberto()
    {
        var events = new List<string>();
        var started = new List<ProcessStartInfo>();

        var declined = Vm(Service(Json(), new Version(2, 7), started: started), new Dialogs(false), events);
        await declined.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.Equal("Versão 2.8 disponível. Atualização cancelada.", declined.UpdateStatus);

        var dialogs = new Dialogs(true);
        var upToDate = Vm(Service(Json(), new Version(2, 8), started: started), dialogs, events);
        await upToDate.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.Equal("Você já tem a versão mais recente (2.8).", upToDate.UpdateStatus);
        Assert.Empty(dialogs.Asked);

        var tampered = Vm(Service(Json(), new Version(2, 7), download: [1, 2, 3], started: started), new Dialogs(true), events);
        await tampered.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.Contains("não confere", tampered.UpdateStatus);

        Assert.Empty(started);
        Assert.Empty(events);

        var notStarted = Vm(Service(Json(), new Version(2, 7), started: started, startOk: false), new Dialogs(true), events);
        await notStarted.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.Equal(["solta-mutex", "pega-mutex"], events);
        Assert.Equal("O instalador não abriu. Baixe a versão nova pela página de releases do GitHub.", notStarted.UpdateStatus);
    }

    [Fact]
    public async Task EmSimulacaoDizOQueSeriaFeitoENaoBaixaNada()
    {
        var events = new List<string>();
        var started = new List<ProcessStartInfo>();
        bool downloaded = false;
        var svc = new UpdateService(new Logger(null), dryRun: true)
        {
            Current = new Version(2, 7),
            DownloadDirectory = _dir,
            FetchLatestJson = _ => Task.FromResult(Json()),
            DownloadFile = (_, _, _, _) => { downloaded = true; return Task.CompletedTask; },
            StartProcess = psi => { started.Add(psi); return true; }
        };
        var vm = Vm(svc, new Dialogs(true), events, dryRun: true);
        await vm.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.Equal("Simulação: baixaria a versão 2.8, conferiria o SHA-256 e rodaria o instalador. Nada foi baixado.", vm.UpdateStatus);
        Assert.False(downloaded);
        Assert.Empty(started);
        Assert.Empty(events);
        Assert.False(Directory.Exists(_dir));
    }

    [Fact]
    public void InstaladorReabreOAppSoNaAtualizacaoSilenciosa()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GueibsOptimizer.sln"))) dir = dir.Parent;
        string iss = File.ReadAllText(Path.Combine(dir!.FullName, "installer", "GueibsOptimizer.iss"));
        Assert.Contains("Check: RelaunchAfterUpdate", iss);
        Assert.Contains("Result := WizardSilent() and (ExpandConstant('{param:RELAUNCH|0}') = '1');", iss);
        // O mesmo mutex que o app solta antes de abrir o instalador.
        Assert.Contains("AppMutex=Local\\GueibsOptimizer.SingleInstance", iss);
        Assert.Contains("@\"Local\\GueibsOptimizer.SingleInstance\"", Regressao.Repo.Read("App.xaml.cs"));
    }
}

/// <summary>Textos da atualização em en/es, inclusive os montados com a versão.</summary>
[Collection("Localization")]
public sealed class AtualizacaoDoAppTraducaoTests
{
    [Theory]
    [InlineData(LocalizationService.English, "Version 2.8 available (you have 2.7).", "Check for and install update", "Download and install version 2.8?")]
    [InlineData(LocalizationService.Spanish, "Versión 2.8 disponible (tienes la 2.7).", "Buscar e instalar actualización", "¿Descargar e instalar la versión 2.8?")]
    public void TextosTraduzidos(string lang, string available, string button, string confirm)
    {
        var l = LocalizationService.Instance;
        l.SetLanguage(lang);
        try
        {
            Assert.Equal(available, l.T("Versão 2.8 disponível (você tem a 2.7)."));
            Assert.Equal(button, l.T("Procurar e instalar atualização"));
            Assert.StartsWith(confirm, l.T("Baixar e instalar a versão 2.8?\n\nO app fecha, o instalador roda sem perguntas e o app abre de novo sozinho no fim. Seus ajustes, perfis e configurações continuam."));
            foreach (var pt in new[]
            {
                "Versão instalada: 2.7", "Você já tem a versão mais recente (2.8).", "Baixando a versão 2.8...",
                "Instalando a versão 2.8: o app vai fechar e abrir de novo sozinho.", "Versão 2.8 disponível. Atualização cancelada.",
                "Simulação: baixaria a versão 2.8, conferiria o SHA-256 e rodaria o instalador. Nada foi baixado.",
                "Procurando a versão mais recente no GitHub...", "O download da atualização falhou. Confira a internet e tente de novo.",
                "O SHA-256 do instalador baixado não confere (esperado aa, veio bb). O arquivo foi apagado e nada foi instalado."
            })
                Assert.NotEqual(pt, l.T(pt));
        }
        finally { l.SetLanguage(LocalizationService.Portuguese); }
    }
}
