using System.ComponentModel;
using System.Text;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-049: numa versão modificada do Windows, qualquer programa chamado chkdsk.exe é recusado (acesso negado, mesmo
/// como administrador, mesmo copiado para outra pasta), e a revisão de integridade parava em "Falhou". A mesma
/// verificação online existe na API de armazenamento do Windows (Repair-Volume -Scan), que agora é usada nesse caso.
/// Os testes usam um iniciador falso: nada roda no Windows de verdade.
/// </summary>
[Collection("Localization")]
public sealed class Bug049_ChkdskBloqueadoUsaVerificacaoDoWindows
{
    private sealed class FakeLauncher(string? powerShellReply, int powerShellCode = 0)
    {
        public List<(string File, IReadOnlyList<string> Args)> Calls { get; } = [];

        public Task<int> Launch(string fileName, IReadOnlyList<string> args, Encoding encoding, StringBuilder output,
            IProgress<string>? lines, CancellationToken ct)
        {
            Calls.Add((fileName, args));
            if (fileName.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase))
            {
                if (powerShellReply is null) throw new Win32Exception(5);
                output.AppendLine(powerShellReply);
                return Task.FromResult(powerShellCode);
            }
            throw new Win32Exception(5); // o Windows recusa o chkdsk.exe e também o sfc.exe neste teste
        }

        public string DecodedScript()
        {
            var args = Calls.Single(c => c.File == "powershell.exe").Args;
            int i = args.ToList().IndexOf("-EncodedCommand");
            Assert.True(i >= 0, "PowerShell só com -EncodedCommand.");
            return Encoding.Unicode.GetString(Convert.FromBase64String(args[i + 1]));
        }
    }

    private static Task<IntegrityResult> Run(FakeLauncher fake, IntegrityTool tool, List<string>? lines = null) =>
        new IntegrityToolRunner(new Logger(null), dryRun: false, fake.Launch)
            .RunAsync(IntegrityCommands.For(tool, "C:"), lines is null ? null : new Sync(lines), CancellationToken.None);

    private sealed class Sync(List<string> lines) : IProgress<string>
    {
        public void Report(string value) => lines.Add(value);
    }

    [Fact]
    public async Task ChkdskBloqueadoFazAVerificacaoPeloWindowsEDaOk()
    {
        var fake = new FakeLauncher("REPAIR-STATUS=NoErrorsFound");
        var lines = new List<string>();
        var r = await Run(fake, IntegrityTool.ChkdskScan, lines);

        Assert.Equal(IntegrityOutcome.Ok, r.Outcome);
        Assert.Contains("chkdsk.exe está bloqueado", r.Summary);
        Assert.Equal(["chkdsk.exe", "powershell.exe"], fake.Calls.Select(c => c.File));
        Assert.Contains("Repair-Volume -DriveLetter 'C' -Scan", fake.DecodedScript());
        Assert.DoesNotContain("-SpotFix", fake.DecodedScript());
        Assert.DoesNotContain("-OfflineScanAndFix", fake.DecodedScript());
        Assert.Contains("> Repair-Volume -DriveLetter C -Scan", lines);
    }

    [Theory]
    [InlineData("ScanErrorsFoundNeedSpotFix", IntegrityOutcome.ErrorsFound, true)]
    [InlineData("NeedOfflineScanAndFix", IntegrityOutcome.ErrorsFound, true)]
    [InlineData("ScanErrorsFoundAndFixedOnline", IntegrityOutcome.Repaired, false)]
    [InlineData("ScanNoErrorsFound", IntegrityOutcome.Ok, false)]
    [InlineData("ScanNeedsRetry", IntegrityOutcome.Failed, false)]
    public async Task ResultadoDoWindowsViraOMesmoResultadoDoChkdsk(string status, IntegrityOutcome expected, bool offersRepair)
    {
        var r = await Run(new FakeLauncher("REPAIR-STATUS=" + status), IntegrityTool.ChkdskScan);
        Assert.Equal(expected, r.Outcome);
        Assert.Equal(offersRepair, r.OfferChkdskRepair);
    }

    [Fact]
    public async Task SeAVerificacaoDoWindowsTambemFalharODizHonestamente()
    {
        var erro = await Run(new FakeLauncher("REPAIR-ERROR=Access denied", 1), IntegrityTool.ChkdskScan);
        Assert.Equal(IntegrityOutcome.Failed, erro.Outcome);
        Assert.Contains("não pôde ser feita", erro.Summary);

        var semPowerShell = await Run(new FakeLauncher(null), IntegrityTool.ChkdskScan);
        Assert.Equal(IntegrityOutcome.Failed, semPowerShell.Outcome);
        Assert.Contains("bloqueou a execução do chkdsk.exe", semPowerShell.Summary);
    }

    [Fact]
    public async Task OutraFerramentaBloqueadaContinuaComAMensagemDeBloqueio()
    {
        var fake = new FakeLauncher("REPAIR-STATUS=NoErrorsFound");
        var r = await Run(fake, IntegrityTool.Sfc);
        Assert.Equal(IntegrityOutcome.Failed, r.Outcome);
        Assert.Contains("bloqueou a execução do sfc.exe", r.Summary);
        Assert.DoesNotContain(fake.Calls, c => c.File == "powershell.exe");
    }

    [Theory]
    [InlineData("C:", 'C')]
    [InlineData("d", 'D')]
    [InlineData(@"E:\", 'E')]
    [InlineData("C:'; Remove-Item x", null)]
    [InlineData("", null)]
    public void SoUmaLetraDeDiscoEntraNoScript(string drive, char? expected) =>
        Assert.Equal(expected, IntegrityCommands.DriveLetter(drive));

    [Fact]
    public void ResumosTemTraducao()
    {
        var l = LocalizationService.Instance;
        try
        {
            foreach (var status in new[] { "NoErrorsFound", "ScanErrorsFoundAndFixedOnline", "ScanErrorsFoundNeedSpotFix", "", "ScanNeedsRetry" })
            {
                var pt = IntegrityCommands.InterpretStorageScan(0, status.Length == 0 ? "" : "REPAIR-STATUS=" + status).Summary;
                foreach (var lang in new[] { "en", "es" })
                {
                    l.SetLanguage(lang);
                    Assert.NotEqual(pt, LocalizationService.Tr(pt));
                }
                l.SetLanguage(LocalizationService.Portuguese);
            }
        }
        finally { l.SetLanguage(LocalizationService.Portuguese); }
    }
}
