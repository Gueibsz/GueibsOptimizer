using System.Text;
using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-062: no Windows 10 recém-formatado, 22 de 25 apps do Debloat falharam com 0x80070002 no Remove-AppxPackage
/// -AllUsers, continuaram instalados e a tela mostrou o XML do PowerShell (#&lt; CLIXML) em vez do motivo.
/// Agora o app tenta de novo só na conta da pessoa e mostra só a mensagem do Windows. Nada roda de verdade aqui.
/// </summary>
public class Bug062_DebloatQueFalhaEmTodasAsContas
{
    private const string FullName = "Microsoft.XboxGamingOverlay_2.34.28001.0_x64__8wekyb3d8bbwe";

    /// <summary>Trecho real do log do app (19/12, Windows 10 22H2).</summary>
    private const string RealClixml =
        "#< CLIXML\r\n<Objs Version=\"1.1.0.1\" xmlns=\"http://schemas.microsoft.com/powershell/2004/04\"><Obj S=\"progress\" RefId=\"0\"><TN RefId=\"0\"><T>System.Management.Automation.PSCustomObject</T><T>System.Object</T></TN><MS><I64 N=\"SourceId\">1</I64><PR N=\"Record\"><AV>Preparing modules for first use.</AV><AI>0</AI><Nil /><PI>-1</PI><PC>-1</PC><T>Completed</T><SR>-1</SR><SD> </SD></PR></MS></Obj>" +
        "<S S=\"Error\">Remove-AppxPackage : Removal failed. Please contact your software vendor._x000D__x000A_</S>" +
        "<S S=\"Error\">Deployment Remove operation with target volume C: on Package Microsoft.XboxGamingOverlay_2.34.28001.0_x005F_x64__8wekyb3d8bbwe from:   failed with error 0x80070002._x000D__x000A_</S></Objs>";

    [Fact]
    public async Task FalhaEmTodasAsContas_RemoveDestaConta()
    {
        var runner = new ScriptRunner(allUsersFails: true, thisAccountFails: false);
        var (results, undo) = await Remove(runner);

        var r = Assert.Single(results);
        Assert.True(r.Success);
        Assert.Equal(DebloatService.RemovedThisAccount, r.Message);
        Assert.Equal(2, runner.Scripts.Count);
        Assert.Contains("-AllUsers", runner.Scripts[0]);
        Assert.DoesNotContain("-AllUsers", runner.Scripts[1]);
        Assert.Contains(FullName, runner.Scripts[1]);
        Assert.NotNull(undo); // desfazer continua possível
    }

    [Fact]
    public async Task FalhaNasDuasVias_MostraSoAMensagemDoWindows()
    {
        var runner = new ScriptRunner(allUsersFails: true, thisAccountFails: true);
        var (results, _) = await Remove(runner);

        var r = Assert.Single(results);
        Assert.False(r.Success);
        Assert.Equal("Removal failed. Please contact your software vendor.", r.Message);
        Assert.DoesNotContain("CLIXML", r.Message);
        Assert.DoesNotContain("<", r.Message);
    }

    [Fact]
    public async Task RemoveDeTodasAsContas_NaoTentaDeNovo()
    {
        var runner = new ScriptRunner(allUsersFails: false, thisAccountFails: false);
        var (results, _) = await Remove(runner);

        Assert.Equal("Removido.", Assert.Single(results).Message);
        Assert.Single(runner.Scripts);
    }

    [Fact]
    public void TodoScriptDeRemocaoDesligaOProgresso()
    {
        foreach (var script in new[] { DebloatService.RemoveScript(FullName, true), DebloatService.RemoveScript(FullName, false), DebloatService.ProvisionedScript(FullName) })
            Assert.StartsWith("$ProgressPreference = 'SilentlyContinue'", script);
    }

    [Fact]
    public void ErroEmClixmlViraTextoLegivel()
    {
        string text = DebloatService.ErrorText(new ShellResult(1, string.Empty, RealClixml, false));

        Assert.DoesNotContain("CLIXML", text);
        Assert.DoesNotContain("<", text);
        Assert.DoesNotContain("_x00", text);
        Assert.Contains("Removal failed. Please contact your software vendor.", text);
        Assert.Contains("Microsoft.XboxGamingOverlay_2.34.28001.0_x64__8wekyb3d8bbwe", text);
        Assert.Contains("0x80070002", text);
    }

    [Fact]
    public void SemTextoNenhum_UsaAMensagemPadrao() =>
        Assert.Equal(DebloatService.Refused, DebloatService.ErrorText(new ShellResult(1, string.Empty, " ", false)));

    private static async Task<(IReadOnlyList<DebloatResult>, string?)> Remove(ScriptRunner runner)
    {
        using var key = new TestRegistryKey();
        var ctx = new TweakContext(key.Logger, key.Store, dryRun: false, processes: runner);
        var item = DebloatRules.Classify(DebloatService.Catalog,
            [new InstalledPackage("Microsoft.XboxGamingOverlay", FullName, "CN=Microsoft", false, false, 1024)], new Dictionary<string, string>()).Single();
        var results = await new DebloatService(ctx).RemoveAsync(new DebloatPlan([item], [], IncludeProvisioned: false));
        return (results, key.Store.GetCustom(DebloatService.UndoPrefix + "Microsoft.XboxGamingOverlay", "store-id"));
    }

    /// <summary>Executor falso: lê o script de -EncodedCommand e responde como o Windows respondeu no PC do relato.</summary>
    private sealed class ScriptRunner(bool allUsersFails, bool thisAccountFails) : IProcessRunner
    {
        public List<string> Scripts { get; } = [];

        public Task<ShellResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, Encoding? outputEncoding, CancellationToken ct)
        {
            string script = Encoding.Unicode.GetString(Convert.FromBase64String(arguments[arguments.Count - 1]));
            Scripts.Add(script);
            bool fails = script.Contains("-AllUsers") ? allUsersFails : thisAccountFails;
            return Task.FromResult(fails
                ? new ShellResult(1, DebloatService.ErrorPrefix + "Removal failed. Please contact your software vendor.\r\n", string.Empty, false)
                : new ShellResult(0, string.Empty, string.Empty, false));
        }
    }
}
