using GueibsOptimizer.Core;
using GueibsOptimizer.Services.Tweaks;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests.Bateria;

/// <summary>Windows 10 22H2 (19045), 11 23H2 (22631) e 11 24H2 (26100) simulados: o que é só do 11 vira "não aplicável", sem exceção.</summary>
public class VersoesWindowsTests
{
    /// <summary>Ajustes que dependem da versão: os de OsInfo.Requirements e os declarativos com windowsVersions/minBuild.</summary>
    private static Dictionary<string, Func<int, bool>> ExpectedByVersion(FakeSystem sys)
    {
        var map = new Dictionary<string, Func<int, bool>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, req) in OsInfo.Requirements)
            map[id] = b => b >= req.MinBuild;
        foreach (var t in sys.Tweaks.All.OfType<DeclarativeTweak>())
        {
            var d = t.Definition;
            if (d.WindowsVersions.Count == 2 && d.MinBuild == 0) continue;
            map[t.Id] = b => d.WindowsVersions.Contains(b >= 22000 ? 11 : 10) && b >= d.MinBuild;
        }
        return map;
    }

    [Theory]
    [InlineData(19045)]
    [InlineData(22631)]
    [InlineData(26100)]
    public void AjustesDependentesDaVersaoSeguemOBuild(int build)
    {
        using var sim = OsInfo.Simulate(build);
        using var sys = new FakeSystem();
        var wrong = new List<string>();
        foreach (var (id, expected) in ExpectedByVersion(sys))
        {
            var t = sys.Tweaks.Find(id);
            if (t is null) { wrong.Add($"{id}: não está no TweakRegistry"); continue; }
            bool applicable = t.IsApplicable();
            _ = t.IsApplied(); // nunca pode lançar
            if (applicable != expected(build)) wrong.Add($"{id}: aplicável={applicable}, esperado={expected(build)}");
        }
        Assert.Empty(wrong);
    }

    [Fact]
    public void ItensSoDoWindows11SaoNaoAplicaveisNoWindows10()
    {
        using var sim = OsInfo.Simulate(19045);
        using var sys = new FakeSystem();
        string[] onlyWin11 =
        [
            "privacy.copilot-off", "privacy.recall-policy", "privacy.recall-feature",
            "windows.widgets-off", "windows.classic-context-menu", "windows.taskbar-end-task"
        ];
        foreach (var id in onlyWin11)
        {
            var t = sys.Tweaks.Find(id);
            Assert.NotNull(t);
            Assert.False(t!.IsApplicable(), $"{id} deveria ser não aplicável no Windows 10");
            Assert.NotNull(OsInfo.RequirementText(id) ?? (t is DeclarativeTweak ? "declarativo" : null));
        }
    }

    [Fact]
    public void NoWindows11MaisNovoQuaseTudoEAplicavel()
    {
        using var sim = OsInfo.Simulate(26100);
        using var sys = new FakeSystem();
        var notApplicable = sys.Tweaks.All.Where(t => !t.IsApplicable()).Select(t => t.Id).ToList();
        // Num Windows 11 24H2 simulado completo, nenhum ajuste deveria ficar de fora.
        Assert.Empty(notApplicable);
    }
}
