using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests.Bateria;

/// <summary>
/// Guarda de segurança: aplica TODOS os ajustes num Windows em memória e reprova se algum desligar o UAC, mexer no
/// Defender/Firewall, remover o Edge, desligar o Windows Update de vez ou usar injeção/hooks.
/// Exceção decidida pelo dono em 2026-12-18: a lista fechada OwnRisk.Ids (página "Por sua conta"), que nunca entra em
/// Boost, nível, pontuação ou Otimização Completa. Defender, Firewall e UAC continuam proibidos até nela.
/// </summary>
public class GuardaSegurancaTests
{
    private static readonly string[] ProtectedServiceNames =
        ["WinDefend", "WdNisSvc", "WdFilter", "WdBoot", "Sense", "SecurityHealthService", "wscsvc", "MpsSvc", "BFE",
         "wuauserv", "UsoSvc", "WaaSMedicSvc", "BITS"];

    /// <summary>Serviços do Edge: Manual é aceito (as tarefas agendadas do Edge os iniciam); Desativado quebraria as atualizações.</summary>
    private static readonly string[] EdgeServices = ["edgeupdate", "edgeupdatem", "MicrosoftEdgeElevationService"];

    private static async Task<FakeSystem> ApplyEverythingAsync(int build)
    {
        using var sim = OsInfo.Simulate(build);
        var sys = new FakeSystem();
        foreach (var t in sys.Tweaks.All.Where(t => t.IsApplicable() && !OwnRisk.IsOwnRisk(t)))
            await t.ApplyAsync();
        return sys;
    }

    private static string DecodedCommandLine((string File, IReadOnlyList<string> Args) call)
    {
        var args = call.Args.ToList();
        int i = args.FindIndex(a => a.Equals("-EncodedCommand", StringComparison.OrdinalIgnoreCase));
        if (i >= 0 && i + 1 < args.Count) args[i + 1] = Encoding.Unicode.GetString(Convert.FromBase64String(args[i + 1]));
        return call.File + " " + string.Join(' ', args);
    }

    public static IEnumerable<string> Violations(FakeSystem sys)
    {
        foreach (var w in sys.Registry.Writes)
        {
            string loc = w.Location;
            if (Regex.IsMatch(loc, @"\\Policies\\System\\(EnableLUA|ConsentPromptBehaviorAdmin|PromptOnSecureDesktop)$", RegexOptions.IgnoreCase))
                yield return $"UAC: {loc}";
            if (loc.Contains(@"\Windows Defender", StringComparison.OrdinalIgnoreCase) || loc.Contains("Windows Defender Security Center", StringComparison.OrdinalIgnoreCase))
                yield return $"Defender: {loc}";
            if (loc.Contains("FirewallPolicy", StringComparison.OrdinalIgnoreCase) || loc.Contains(@"\WindowsFirewall", StringComparison.OrdinalIgnoreCase))
                yield return $"Firewall: {loc}";
            if (Regex.IsMatch(loc, @"\\WindowsUpdate\\AU\\(NoAutoUpdate|AUOptions)$|\\WindowsUpdate\\(DisableWindowsUpdateAccess|DoNotConnectToWindowsUpdateInternetLocations)$", RegexOptions.IgnoreCase))
                yield return $"Windows Update desligado: {loc}";
            foreach (var svc in ProtectedServiceNames)
                if (loc.StartsWith($@"HKLM\SYSTEM\CurrentControlSet\Services\{svc}\", StringComparison.OrdinalIgnoreCase))
                    yield return $"Serviço protegido {svc}: {loc}";
            foreach (var svc in EdgeServices)
                if (loc.Equals($@"HKLM\SYSTEM\CurrentControlSet\Services\{svc}\Start", StringComparison.OrdinalIgnoreCase) && w.Value?.Number == 4)
                    yield return $"Serviço do Edge desativado: {loc}";
            if (loc.Contains(@"\Microsoft\Edge", StringComparison.OrdinalIgnoreCase) && !loc.Contains(@"\Policies\Microsoft\Edge\", StringComparison.OrdinalIgnoreCase)
                && !loc.Contains(@"\Policies\Microsoft\EdgeUpdate\", StringComparison.OrdinalIgnoreCase))
                yield return $"Edge fora das políticas: {loc}";
        }

        foreach (var call in sys.Processes.Calls)
        {
            string line = DecodedCommandLine(call);
            if (Regex.IsMatch(line, @"Set-MpPreference|Remove-MpPreference|Add-MpPreference|DisableRealtimeMonitoring", RegexOptions.IgnoreCase))
                yield return $"Defender por comando: {line}";
            if (Regex.IsMatch(line, @"netsh\s+(adv)?firewall|Set-NetFirewallProfile", RegexOptions.IgnoreCase))
                yield return $"Firewall por comando: {line}";
            if (Regex.IsMatch(line, @"msedge|MicrosoftEdge|setup\.exe.*--uninstall", RegexOptions.IgnoreCase))
                yield return $"Edge por comando: {line}";
            if (call.File.EndsWith("sc.exe", StringComparison.OrdinalIgnoreCase) && call.Args.Count > 1
                && ProtectedServiceNames.Contains(call.Args[1], StringComparer.OrdinalIgnoreCase))
                yield return $"Serviço protegido por comando: {line}";
        }
    }

    [Theory]
    [InlineData(19045)]
    [InlineData(22631)]
    [InlineData(26100)]
    public async Task NenhumAjusteDesligaProtecoesDoWindows(int build)
    {
        using var sys = await ApplyEverythingAsync(build);
        Assert.True(sys.Registry.Writes.Count > 50, "a guarda precisa ver as escritas de verdade");
        Assert.Empty(Violations(sys));
    }

    [Theory]
    [InlineData(19045)]
    [InlineData(22631)]
    [InlineData(26100)]
    public async Task PorSuaContaNuncaMexeEmDefenderFirewallOuUac(int build)
    {
        using var sim = OsInfo.Simulate(build);
        using var sys = new FakeSystem();
        foreach (var t in sys.Tweaks.All.Where(t => OwnRisk.IsOwnRisk(t) && t.IsApplicable()))
            await t.ApplyAsync();
        Assert.DoesNotContain(Violations(sys), v => v.StartsWith("UAC", StringComparison.Ordinal) || v.StartsWith("Defender", StringComparison.Ordinal)
            || v.StartsWith("Firewall", StringComparison.Ordinal) || v.Contains("WinDefend", StringComparison.Ordinal) || v.Contains("MpsSvc", StringComparison.Ordinal));
    }

    [Fact]
    public void PorSuaContaEUmaListaFechadaForaDoBoostDosNiveisEDaPontuacao()
    {
        using var sys = new FakeSystem();
        var own = sys.Tweaks.All.Where(OwnRisk.IsOwnRisk).ToList();
        Assert.Equal(OwnRisk.Ids.Order(), own.Select(t => t.Id).Order());
        foreach (var t in own)
        {
            Assert.Equal(TweakRisk.High, t.Risk);
            Assert.False(t.InBoost, t.Id);
            Assert.Equal(0, sys.Tweaks.PointsOf(t));
            Assert.False(string.IsNullOrWhiteSpace(t.Notice), t.Id);
            Assert.All(PerformanceLevels.All, l => Assert.False(PerformanceLevels.Includes(l, t), $"{t.Id} no nível {l}"));
            Assert.False(GueibsOptimizer.ViewModels.CategoryTweaksViewModel.IsWindows(t), t.Id);
        }
    }

    [Fact]
    public void AGuardaReprovaUmAjusteQueDesligaOUac()
    {
        // Prova de que a guarda funciona: uma escrita proibida tem que ser pega.
        using var sys = new FakeSystem();
        sys.Registry.SetValue(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", RegistryValueData.DWord(0));
        sys.Registry.SetValue(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware", RegistryValueData.DWord(1));
        sys.Registry.SetValue(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\wuauserv", "Start", RegistryValueData.DWord(4));
        Assert.Equal(3, Violations(sys).Count());
    }

    [Fact]
    public void ServicosProtegidosNuncaEntramNosAjustesDeclarativos()
    {
        using var sys = new FakeSystem();
        foreach (var name in ProtectedServiceNames.Where(n => !n.StartsWith("Wd", StringComparison.Ordinal) && !n.Contains("edge", StringComparison.OrdinalIgnoreCase)))
            Assert.Contains(name, DeclarativeTweakLoader.ProtectedServices);
        var touched = sys.Tweaks.All.OfType<DeclarativeTweak>().SelectMany(t => t.Definition.Services).Select(s => s.Name);
        Assert.Empty(touched.Intersect(ProtectedServiceNames, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void ODebloatNuncaRemoveEdgeLojaOuSegurancaDoWindows()
    {
        string[] names = ["Microsoft.MicrosoftEdge.Stable", "Microsoft.MicrosoftEdge", "Microsoft.MicrosoftEdgeDevToolsClient",
                          "Microsoft.SecHealthUI", "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller"];
        var packages = names.Select(n => new InstalledPackage(n, n + "_1.0_x64__8wekyb3d8bbwe", "CN=Microsoft", false, false, 1)).ToList();
        var items = DebloatRules.Classify(DebloatService.Catalog, packages, new Dictionary<string, string>());
        var plan = DebloatRules.BuildPlan(items, includeProvisioned: true);
        Assert.Empty(plan.ToRemove);
        Assert.Empty(DebloatRules.PresetSelection(DebloatPreset.Agressivo, items));
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"D:\")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\*")]
    [InlineData(@"jogos")]
    public void AExclusaoDoDefenderSoAceitaUmaPastaPropria(string path) =>
        Assert.False(DefenderService.IsSafeExclusion(path));

    [Fact]
    public void AExclusaoDoDefenderEhSempreAPastaDoApp() =>
        Assert.True(DefenderService.IsSafeExclusion(DefenderService.AppFolder) || DefenderService.AppFolder.Length <= 3);

    /// <summary>Sem injeção nem hooks (regra de segurança do projeto): nenhuma dessas APIs pode aparecer no código do app.</summary>
    [Fact]
    public void OCodigoNaoUsaInjecaoNemHooks()
    {
        string[] forbidden =
        [
            "CreateRemoteThread", "WriteProcessMemory", "VirtualAllocEx", "SetWindowsHookEx", "NtCreateThreadEx",
            "QueueUserAPC", "LoadLibraryA", "LoadLibraryW", "OpenProcess(PROCESS_ALL_ACCESS", "Detours", "MinHook", "EasyHook"
        ];
        var src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GueibsOptimizer"));
        Assert.True(Directory.Exists(src), src);
        var hits = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .SelectMany(f => forbidden.Where(token => File.ReadAllText(f).Contains(token, StringComparison.Ordinal)).Select(token => $"{Path.GetFileName(f)}: {token}"))
            .ToList();
        Assert.Empty(hits);
    }

    [Fact]
    public void ComandosPermitidosNaoTocamProtecoes()
    {
        foreach (var (id, cmd) in CommandAllowlist.All)
        {
            string text = cmd.FileName + " " + string.Join(" ", cmd.ApplyArgs) + " " + string.Join(" ", cmd.RevertArgs);
            Assert.DoesNotMatch(new Regex("MpPreference|firewall|EnableLUA|wuauserv|msedge", RegexOptions.IgnoreCase), id + " " + text);
        }
    }
    [Theory]
    [InlineData(UpdateMode.SecurityOnly, 7)]
    [InlineData(UpdateMode.Paused, 1)]
    [InlineData(UpdateMode.Paused, 5000)]
    public void ModosDoWindowsUpdateNuncaDesligamDeVezEVoltamExatos(UpdateMode mode, int days)
    {
        using var sys = new FakeSystem();
        var wu = new WindowsUpdateModeService(sys.Context);
        string before = sys.Snapshot();
        var now = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        wu.Apply(mode, days, now);
        Assert.Empty(Violations(sys));
        var state = wu.ReadState(now);
        Assert.Equal(mode, state.Mode);
        if (mode == UpdateMode.Paused)
            Assert.True(state.PausedUntilUtc <= now.AddDays(WindowsUpdateModeService.MaxPauseDays), "pausa acima do limite");
        wu.Restore();
        Assert.Equal(before, sys.Snapshot());
    }
}
