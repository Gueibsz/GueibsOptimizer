using System.IO;
using System.Text.RegularExpressions;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services.Tweaks;
using GueibsOptimizer.Tests.Fakes;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests.Regressao;

// Testes de fixação dos bugs BUG-002 a BUG-025 (já corrigidos antes deste protocolo; ver BUGS_E_REGRAS.md).
// Cada classe falharia se o código voltasse ao estado do bug.

internal static class Repo
{
    public static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GueibsOptimizer.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }

    public static string Src(params string[] parts) => Path.Combine([Root(), "src", "GueibsOptimizer", .. parts]);

    public static string Read(params string[] parts) => File.ReadAllText(Src(parts));

    public static void AssertTranslated(string ptKey)
    {
        foreach (var lang in new[] { LocalizationService.English, LocalizationService.Spanish })
        {
            var table = LocalizationService.LoadEmbedded(lang);
            Assert.True(table.TryGetValue(ptKey, out var v) && !string.IsNullOrWhiteSpace(v), $"{lang}: sem tradução para \"{ptKey}\"");
        }
    }
}

public class Bug002_SlotDeMemoriaLargo
{
    [Fact]
    public void SlotDoPenteTemPeloMenos150Px()
    {
        var m = Regex.Match(Repo.Read("Views", "HardwareView.xaml"), @"x:Name=""Slot""\s+Width=""(\d+)""");
        Assert.True(m.Success, "bloco do slot não encontrado");
        Assert.True(int.Parse(m.Groups[1].Value) >= 150, $"slot com {m.Groups[1].Value} px corta \"8 GB DDR4 2133 MT/s\"");
    }
}

public class Bug005_ComboBoxNoTema
{
    [Fact]
    public void TemaTemEstiloProprioDeComboBox() =>
        Assert.Contains(@"<Style TargetType=""ComboBox"">", Repo.Read("Resources", "Theme.xaml"));
}

public class Bug006_ClockSemPawnIOExplicado
{
    private const string Text = "Clock e potência da CPU: indisponíveis sem o driver PawnIO";

    [Fact]
    public void MonitorExplicaPorQueOClockFalta()
    {
        Assert.Contains(Text, Repo.Read("ViewModels", "HardwareViewModel.cs"));
        Repo.AssertTranslated(Text);
    }
}

public class Bug007_UltimoBootExplicado
{
    [Fact]
    public void RelatorioExplicaOEvento100Ausente() =>
        Assert.Contains("o Windows não registrou o evento 100", Repo.Read("Services", "PerformanceLevels.cs"));
}

public class Bug008_PlanoJaAtivoSemSetactive
{
    [Fact]
    public async Task SegundaAplicacaoNaoReativaOPlano()
    {
        using var sys = new FakeSystem();
        var plan = sys.Tweaks.Find("power.plan")!;
        await plan.ApplyAsync();
        sys.Processes.Calls.Clear();

        await plan.ApplyAsync(); // plano já ativo e valores já no alvo
        Assert.DoesNotContain(sys.Processes.Calls, c => c.Args.Count > 0 && c.Args[0] == "/setactive");
        Assert.True(plan.IsApplied());
    }
}

public class Bug009_BuscaComDica
{
    private const string Hint = "Buscar por nome, descrição ou ID do winget...";

    [Fact]
    public void BuscaDeInstalarAppsTemDicaTraduzida()
    {
        Assert.Contains($"{{l:T '{Hint}'}}", Repo.Read("Views", "InstallAppsView.xaml"));
        Repo.AssertTranslated(Hint);
    }
}

public class Bug010_RelatorioDoCatalogoEmUtf8
{
    [Fact]
    public void RelatorioDoCatalogoNaoTemAcentosCorrompidos()
    {
        var text = File.ReadAllText(Path.Combine(Repo.Root(), "tools", "catalog-report.md"));
        Assert.DoesNotContain('�', text);
        Assert.Contains("Comunicação", text);
    }
}

public class Bug012_SemanalSimuladoDizSeriam
{
    [Fact]
    public void SimulacaoDaRevisaoSemanalDizSeriam()
    {
        var src = Repo.Read("Services", "MaintenanceServices.cs");
        Assert.Matches(new Regex(@"clean\.Simulated\s*\?\s*\$""Revisão semanal \(simulação\):[^""]*seriam removidos"), src);
    }
}

public class Bug013_DesfazerPlanoQueJaEraAtivo
{
    [Fact]
    public async Task DesfazerMantemONossoPlanoQuandoEleJaEraOAtivo()
    {
        using var sys = new FakeSystem();
        const string ours = "bbbbbbbb-0000-4000-8000-000000000001";
        var hp = sys.Processes.Schemes[PowerPlanTweak.HighPerformanceGuid];
        sys.Processes.Schemes[ours] = new FakeProcessRunner.Scheme
        {
            Guid = ours, Name = PowerPlanTweak.PlanName,
            Settings = new Dictionary<string, (string, uint, uint)>(hp.Settings, StringComparer.OrdinalIgnoreCase)
        };
        sys.Processes.Active = ours;
        string before = sys.Snapshot();

        var plan = sys.Tweaks.Find("power.plan")!;
        await plan.ApplyAsync();
        await plan.RevertAsync();

        Assert.Equal(ours, sys.Processes.Active);
        Assert.NotEqual(PowerPlanTweak.BalancedGuid, sys.Processes.Active);
        Assert.Equal(before, sys.Snapshot());
    }
}

public class Bug016_PontosNormalizadosNoRelatorio
{
    [Fact]
    public void RelatorioUsaOsPontosDoTweakRegistry()
    {
        var src = Repo.Read("Services", "DryRunReporter.cs");
        Assert.Contains("registry.PointsOf(t)} pts", src);
        Assert.DoesNotContain("t.Points} pts", src);
        using var sys = new FakeSystem();
        Assert.Equal(100, sys.Tweaks.All.Sum(sys.Tweaks.PointsOf));
    }
}

public class Bug017_LiberarRamTraduzido
{
    [Theory]
    [InlineData("Liberar RAM")]
    [InlineData("Liberando...")]
    public void TextosDaLimpezaDeRamTemTraducao(string key) => Repo.AssertTranslated(key);
}

public class Bug020_DryRunDoPlanoNaoDependeDoPc
{
    [Fact]
    public async Task DryRunDoPlanoSoLeEDependeApenasDoFake()
    {
        using var sys = new FakeSystem(dryRun: true);
        string before = sys.Snapshot();
        await sys.Tweaks.Find("power.plan")!.ApplyAsync();
        Assert.All(sys.Processes.Calls, c => Assert.Contains(c.Args[0], new[] { "/list", "/qh" }));
        Assert.Empty(sys.Registry.Writes);
        Assert.Equal(before, sys.Snapshot());
    }
}

public class Bug021_TaxaDeAtualizacaoComTolerancia
{
    [Fact]
    public void AutotesteAceitaUmHzDeDiferencaDoWmi() =>
        Assert.Contains("Math.Abs(h - m.CurrentHz) <= 1", Repo.Read("Services", "SelfTest", "SelfTestRunner.cs"));
}

public class Bug023_TextoDeInicioComOWindows
{
    [Fact]
    public void ConfiguracoesFalamDaOpcaoIniciarComOWindows()
    {
        var xaml = Repo.Read("Views", "SettingsView.xaml");
        Assert.Contains("para abrir junto com o Windows, ligue a opção Iniciar com o Windows", xaml);
        Assert.DoesNotMatch(new Regex("nunca (inicia|abre) (junto )?com o Windows", RegexOptions.IgnoreCase), xaml);
    }
}

public class Bug024_TitulosDoMenuCurtos
{
    public const int MaxLength = 21;

    [Fact]
    public void TitulosDoMenuCabemEmTodosOsIdiomas()
    {
        var titles = NavLayout.Groups.SelectMany(g => g.Titles).ToList();
        var tooLong = titles.Where(t => t.Length > MaxLength).Select(t => $"pt: {t}").ToList();
        foreach (var lang in new[] { LocalizationService.English, LocalizationService.Spanish })
        {
            var table = LocalizationService.LoadEmbedded(lang);
            tooLong.AddRange(titles.Where(t => table.TryGetValue(t, out var v) && v.Length > MaxLength).Select(t => $"{lang}: {table[t]}"));
        }
        Assert.Empty(tooLong);
    }
}

public class Bug025_AutotesteSemanalLeOTextoReal
{
    [Fact]
    public void AutotesteProcuraOTextoQueOAppEscreveEmSimulacao()
    {
        const string logged = "Revisão semanal (simulação):";
        Assert.Contains(logged, Repo.Read("Services", "MaintenanceServices.cs"));
        Assert.Contains(logged, Repo.Read("Services", "SelfTest", "SelfTestRunner.cs"));
    }
}
