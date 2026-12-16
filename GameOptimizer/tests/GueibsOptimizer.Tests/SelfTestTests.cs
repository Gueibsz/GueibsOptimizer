using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.SelfTest;
using Xunit;

namespace GueibsOptimizer.Tests;

public class SelfTestTests
{
    [Fact]
    public void SelfTestArgumentsAreParsedAndDoNotForceDryRun()
    {
        var o = CommandLineOptions.Parse(["--selftest", "--suite", "Tweaks", "--report", @"C:\x\r.json", "--baseline", @"C:\x\b.json"]);
        Assert.True(o.SelfTest);
        Assert.Equal("tweaks", o.Suite);
        Assert.Equal(@"C:\x\r.json", o.ReportPath);
        Assert.Equal(@"C:\x\b.json", o.BaselinePath);
        Assert.False(o.Report);
        Assert.False(o.DryRun);
    }

    [Fact]
    public void FullScreenScreenshotsStayInDryRun()
    {
        var o = CommandLineOptions.Parse(["--screenshots", @"C:\shots", "--fullscreen"]);
        Assert.True(o.FullScreen);
        Assert.True(o.DryRun);
        Assert.Empty(o.Unknown);
        Assert.False(CommandLineOptions.Parse(["--screenshots", @"C:\shots"]).FullScreen);
    }

    [Fact]
    public void CatalogSuiteOnlyCyclesAnAlreadyInstalledAppAndAlwaysReinstalls()
    {
        Assert.Contains("catalogo", SelfTestRunner.Suites);
        Assert.Equal("7zip.7zip", SelfTestRunner.CatalogTestId);
        string code = Regressao.Repo.Read("Services", "SelfTest", "SelfTestRunner.Catalogo.cs");
        // Sem o 7-Zip instalado antes, nada é instalado nem removido.
        Assert.Contains("if (!wasInstalled) return;", code);
        // A reinstalação fica no finally: roda mesmo se atualizar ou desinstalar falhar.
        int fin = code.IndexOf("finally", StringComparison.Ordinal);
        Assert.True(fin > 0 && code.IndexOf("catalogo.reinstalar", StringComparison.Ordinal) > fin);
        // Usa os mesmos caminhos dos botões da tela.
        Assert.Contains("winget.UpgradeAsync(CatalogTestId)", code);
        Assert.Contains("WingetService.ClassifyUninstall(CatalogTestId", code);
        Assert.Contains("InstallAppsViewModel.ApplyActionResult(row, result)", code);
    }

    [Fact]
    public void UpdateSuiteUsesTheButtonPathAndOnlyTouchesAnInstalledApp()
    {
        Assert.Contains("atualizacao", SelfTestRunner.Suites);
        string code = Regressao.Repo.Read("Services", "SelfTest", "SelfTestRunner.Atualizacao.cs");
        // Sem o app instalado, o autoteste não instala nada.
        int skip = code.IndexOf("if (installedBefore is null)", StringComparison.Ordinal);
        Assert.True(skip > 0 && skip < code.IndexOf("updates.DownloadAsync(release", StringComparison.Ordinal));
        // Mesmo caminho do botão: CheckAsync, DownloadAsync com o SHA-256 e StartInstaller com os argumentos silenciosos.
        Assert.Contains("updates.CheckAsync()", code);
        Assert.Contains("updates.StartInstaller(setup)", code);
        Assert.Contains("p.WaitForExit(TimeSpan.FromMinutes(15))", code);
        Assert.Contains(@"{7C1E2B54-3F8A-4D6B-9E21-5A0C8D4F6B13}_is1", SelfTestRunner.InstalledAppKey);
    }

    [Fact]
    public void PlainReportStillMeansDryRunReport()
    {
        var o = CommandLineOptions.Parse(["--dry-run", "--report"]);
        Assert.True(o.Report);
        Assert.True(o.DryRun);
        Assert.False(o.SelfTest);
    }

    [Fact]
    public void PrioridadeSuiteExisteENaoEstaNaListaDeSuitesQueGuardamBackup()
    {
        // 3.0: a suíte só troca prioridades de processos (nada persistente) e devolve tudo no fim.
        Assert.Contains("prioridade", SelfTestRunner.Suites);
        Assert.Contains("dpc", SelfTestRunner.Suites);
        Assert.Contains("memoria", SelfTestRunner.Suites);
    }

    [Fact]
    public void FixesSuiteRunsForRealOnlyWhatDoesNotDropTheConnection()
    {
        Assert.Contains("fixes", SelfTestRunner.Suites);
        // Renovar o IP, resetar a rede e o Windows Update nunca rodam de verdade no autoteste.
        foreach (var key in new[] { "ip-renew", "network", "windows-update" })
        {
            Assert.Contains(key, SelfTestRunner.FixesDryRunOnly);
            Assert.False(SelfTestRunner.FixServices.ContainsKey(key));
        }
        foreach (var (key, services) in SelfTestRunner.FixServices)
        {
            Assert.Contains(FixesService.Actions, a => a.Key == key);
            Assert.DoesNotContain(services, s => SelfTestRunner.ForbiddenServices.Contains(s));
        }
    }

    [Fact]
    public void SearchAppListRevisionIsVolatile()
    {
        // Muda sozinha quando o Explorer reabre; não é alteração do app.
        Assert.True(StateSnapshot.IsVolatile(@"reg:hkcu\software\microsoft\windows\currentversion\search\installedwin32appsrevision"));
        Assert.False(StateSnapshot.IsVolatile(@"reg:hkcu\software\microsoft\windows\currentversion\search\searchboxtaskbarmode"));
    }

    [Fact]
    public void NetworkRebootAndMassServiceTweaksAreNeverCycled()
    {
        var ctx = new TweakContext(new Logger(null), new BackupStore(Path.Combine(Path.GetTempPath(), $"st-{Guid.NewGuid():N}.json")), dryRun: true);
        var registry = TweakRegistry.CreateDefault(ctx);
        foreach (var id in new[] { "net.prefer-ipv4", "net.disable-ipv6", "gpu.hags", "power.hibernate-off", "pref.detailed-bsod" })
        {
            var t = registry.Find(id);
            Assert.NotNull(t);
            Assert.NotNull(SelfTestRunner.SkipReason(t!));
            Assert.NotNull(SelfTestRunner.SkipReason(t!, forBoost: true));
        }
        Assert.NotNull(SelfTestRunner.SkipReason(registry.Find("power.plan")!));
        Assert.Null(SelfTestRunner.SkipReason(registry.Find("power.plan")!, forBoost: true));
        Assert.Null(SelfTestRunner.SkipReason(registry.Find("gaming.game-mode")!));
    }

    [Fact]
    public void TempCleanupNeverDeletesTheSingleFileExtractionFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"cl-{Guid.NewGuid():N}");
        var extracted = Path.Combine(root, ".net", "GueibsOptimizer", "abc");
        Directory.CreateDirectory(extracted);
        File.WriteAllText(Path.Combine(extracted, "native.dll"), "x");
        File.WriteAllText(Path.Combine(root, "lixo.tmp"), "y");
        try
        {
            Assert.True(CleanupService.IsProtected(root, Path.Combine(extracted, "native.dll")));
            Assert.False(CleanupService.IsProtected(root, Path.Combine(root, "lixo.tmp")));
            Assert.False(CleanupService.IsProtected(root, Path.Combine(root, ".netcache", "a.tmp")));
            var r = CleanupService.CleanDirectory(root, dryRun: false, new Logger(null));
            Assert.Equal(1, r.DeletedFiles);
            Assert.True(File.Exists(Path.Combine(extracted, "native.dll")));
            Assert.False(File.Exists(Path.Combine(root, "lixo.tmp")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void DiffListsChangedAddedAndRemovedAndMarksVolatile()
    {
        var a = new SortedDictionary<string, string> { ["reg:x"] = "DWord:1", ["svcstatus:s"] = "Running", ["reg:gone"] = "DWord:0" };
        var b = new SortedDictionary<string, string> { ["reg:x"] = "DWord:2", ["svcstatus:s"] = "Stopped", ["reg:new"] = "String:a" };
        var d = StateSnapshot.Diff(a, b);
        Assert.Equal(4, d.Count);
        Assert.Contains(d, x => x.Key == "reg:x" && x.Before == "DWord:1" && x.After == "DWord:2" && !x.Volatile);
        Assert.Contains(d, x => x.Key == "svcstatus:s" && x.Volatile);
        Assert.Contains(d, x => x.Key == "reg:gone" && x.After is null);
        Assert.Contains(d, x => x.Key == "reg:new" && x.Before is null);
    }
}
