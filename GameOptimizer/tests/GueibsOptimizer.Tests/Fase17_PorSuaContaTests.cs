using System.IO;
using System.Text.Json;
using System.Xml.Linq;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;
using GueibsOptimizer.Tests.Fakes;
using GueibsOptimizer.ViewModels;
using Xunit;

namespace GueibsOptimizer.Tests;

/// <summary>
/// Fase 17: página "Por sua conta". O contrato aplicar/desfazer de cada ajuste "risco." já roda em
/// Bateria/ContratoAjustesTests; aqui ficam os casos de cada item (leitura, recusa, entrada automática, ShutUp10++, ISO).
/// </summary>
public class Fase17_PorSuaContaTests
{
    // ---------- Teredo ----------

    [Theory]
    [InlineData("Teredo Parameters\n---------------\nType                    : client\nServer Name : win1910.ipv6.microsoft.com\nState : qualified", "client")]
    [InlineData("Parâmetros do Teredo\n---------------\nTipo                    : disabled\nEstado : offline", "disabled")]
    [InlineData("Teredo Parameters\nType : default\n", "default")]
    [InlineData("Nada aqui", null)]
    public void TipoDoTeredoLidoEmQualquerIdioma(string output, string? expected) =>
        Assert.Equal(expected, TeredoOffTweak.ParseType(output));

    [Fact]
    public async Task TeredoVoltaAoTipoQueEstavaAntes()
    {
        using var sys = new FakeSystem();
        sys.Processes.TeredoType = "enterpriseclient";
        var t = sys.Tweaks.Find("risco.teredo-off")!;
        await t.ApplyAsync();
        Assert.Equal("disabled", sys.Processes.TeredoType);
        await t.RevertAsync();
        Assert.Equal("enterpriseclient", sys.Processes.TeredoType);
    }

    // ---------- OpenSSH ----------

    [Fact]
    public void EstadoDoOpenSshLido()
    {
        Assert.Equal(new SshServerTweak.SshState(true, "Automatic", true), SshServerTweak.Parse("Installed|Automatic|Running\r\n"));
        Assert.Equal(new SshServerTweak.SshState(false, "Manual", false), SshServerTweak.Parse("NotPresent||"));
        Assert.Null(SshServerTweak.Parse(""));
        Assert.Null(SshServerTweak.Parse("|Manual|Running"));
    }

    [Fact]
    public void DesfazerOpenSshRemoveSoOQueOAppInstalou()
    {
        var removes = SshServerTweak.RevertScript(new SshServerTweak.SshState(false, "Manual", false));
        Assert.Contains("Remove-WindowsCapability", removes);
        Assert.Contains("Remove-NetFirewallRule -Name 'OpenSSH-Server-In-TCP'", removes);

        var keeps = SshServerTweak.RevertScript(new SshServerTweak.SshState(true, "Manual", false));
        Assert.DoesNotContain("Remove-WindowsCapability", keeps);
        Assert.Contains("Set-Service -Name sshd -StartupType 'Manual'", keeps);
        Assert.Contains("Stop-Service", keeps);
    }

    [Fact]
    public async Task OpenSshJaInstaladoVoltaAoManualParado()
    {
        using var sys = new FakeSystem();
        sys.Processes.SshState = "Installed|Manual|Stopped";
        var t = sys.Tweaks.Find("risco.ssh-server")!;
        Assert.False(t.IsApplied());
        await t.ApplyAsync();
        Assert.True(t.IsApplied());
        await t.RevertAsync();
        Assert.Equal("Installed|Manual|Stopped", sys.Processes.SshState);
    }

    // ---------- Edge ----------

    [Fact]
    public async Task EdgeRecusadoPeloWindowsNaoDeixaNadaMudado()
    {
        using var sys = new FakeSystem();
        sys.Processes.EdgeRefuses = true;
        var t = sys.Tweaks.Find("risco.edge-remove")!;
        string before = sys.Snapshot();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(t.ApplyAsync);
        Assert.Contains("recusou remover o Edge", ex.Message);
        Assert.Equal(before, sys.Snapshot());
        Assert.Empty(sys.Context.Backup.ForTweak(t.Id));
    }

    [Fact]
    public async Task EdgeNaoTocaNoWebView2()
    {
        using var sys = new FakeSystem();
        await sys.Tweaks.Find("risco.edge-remove")!.ApplyAsync();
        Assert.DoesNotContain(sys.Processes.Calls, c => string.Join(' ', c.Args).Contains("WebView", StringComparison.OrdinalIgnoreCase));
        Assert.EndsWith(@"131.0.2903.112\Installer\setup.exe", sys.Processes.Calls.Single(c => c.File.EndsWith("setup.exe", StringComparison.Ordinal)).File);
    }

    // ---------- BitLocker ----------

    [Fact]
    public async Task DiscoSemCriptografiaSoGravaOBloqueio()
    {
        using var sys = new FakeSystem();
        sys.Processes.BitLockerStatus = "FullyDecrypted";
        var t = sys.Tweaks.Find("risco.bitlocker-off")!;
        Assert.False(t.IsApplied());
        await t.ApplyAsync();
        Assert.True(t.IsApplied());
        await t.RevertAsync();
        Assert.Equal("FullyDecrypted", sys.Processes.BitLockerStatus);
        Assert.DoesNotContain(sys.Processes.Calls, c => DecodedScript(c.Args).Contains("Enable-BitLocker", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DiscoCriptografadoVoltaCriptografado()
    {
        using var sys = new FakeSystem();
        var t = sys.Tweaks.Find("risco.bitlocker-off")!;
        await t.ApplyAsync();
        Assert.Equal("FullyDecrypted", sys.Processes.BitLockerStatus);
        await t.RevertAsync();
        Assert.Equal("FullyEncrypted", sys.Processes.BitLockerStatus);
    }

    private static string DecodedScript(IReadOnlyList<string> args)
    {
        int i = args.ToList().IndexOf("-EncodedCommand");
        return i < 0 ? string.Empty : System.Text.Encoding.Unicode.GetString(Convert.FromBase64String(args[i + 1]));
    }

    // ---------- Página ----------

    [Fact]
    public void PaginaNoMenuComTituloCurtoNosTresIdiomas()
    {
        Assert.Contains(NavLayout.Groups, g => g.Titles.Contains("Por sua conta"));
        foreach (var lang in new[] { "en", "es" })
        {
            var table = LocalizationService.LoadEmbedded(lang);
            Assert.True(table.TryGetValue("Por sua conta", out var title), lang);
            Assert.InRange(title!.Length, 1, 21);
        }
    }

    [Fact]
    public void WindowsUpdateNaoDizMaisQueOAppNaoOferece()
    {
        var xaml = File.ReadAllText(Path.Combine(Regressao.Repo.Src(), "Views", "WindowsUpdateView.xaml"));
        Assert.DoesNotContain("o app não oferece desativar", xaml);
        Assert.Contains("página Por sua conta", xaml);
    }

    // ---------- Entrada automática ----------

    private sealed class MemoryLsa : ILsaSecrets
    {
        public Dictionary<string, string> Secrets { get; } = [];
        public void Store(string key, string? value)
        {
            if (value is null) Secrets.Remove(key);
            else Secrets[key] = value;
        }
    }

    [Fact]
    public async Task EntradaAutomaticaGuardaASenhaSoNoLsaEDesfazVoltaTudo()
    {
        using var sim = OsInfo.Simulate(22631);
        using var sys = new FakeSystem();
        sys.Registry.Seed(RegHive.LocalMachine, AutoLogonService.WinlogonKey, "DefaultUserName", RegistryValueData.String("antiga"));
        sys.Registry.Seed(RegHive.LocalMachine, AutoLogonService.WinlogonKey, "DefaultPassword", RegistryValueData.String("texto-puro"));
        sys.Registry.Seed(RegHive.LocalMachine, AutoLogonService.PasswordLessKey, "DevicePasswordLessBuildVersion", RegistryValueData.DWord(2));
        var lsa = new MemoryLsa();
        var svc = new AutoLogonService(sys.Context, lsa);
        string before = sys.Snapshot();

        var r = svc.Enable("jogador", "PC-TESTE", "segredo-123");
        Assert.True(r.Success);
        Assert.True(svc.IsEnabled());
        Assert.Equal("segredo-123", lsa.Secrets[AutoLogonService.SecretName]);
        Assert.Null(sys.Registry.GetValue(RegHive.LocalMachine, AutoLogonService.WinlogonKey, "DefaultPassword"));
        Assert.Equal(0u, sys.Registry.GetValue(RegHive.LocalMachine, AutoLogonService.PasswordLessKey, "DevicePasswordLessBuildVersion")!.Number);
        Assert.DoesNotContain("segredo-123", sys.Snapshot());
        Assert.DoesNotContain("segredo-123", JsonSerializer.Serialize(sys.Context.Backup.All));

        await svc.UndoAsync(AutoLogonService.UndoId);
        Assert.Equal(before, sys.Snapshot());
        Assert.Empty(lsa.Secrets);
        Assert.Empty(sys.Context.Backup.ForTweak(AutoLogonService.UndoId));
    }

    [Fact]
    public void EntradaAutomaticaEmSimulacaoNaoMudaNada()
    {
        using var sys = new FakeSystem(dryRun: true);
        var lsa = new MemoryLsa();
        var svc = new AutoLogonService(sys.Context, lsa);
        string before = sys.Snapshot();
        var r = svc.Enable("jogador", "PC-TESTE", "segredo-123");
        Assert.True(r.Simulated);
        Assert.Contains("seria ligada", r.Message);
        Assert.Equal(before, sys.Snapshot());
        Assert.Empty(lsa.Secrets);
    }

    [Fact]
    public void EntradaAutomaticaSemContaERecusada()
    {
        using var sys = new FakeSystem();
        Assert.False(new AutoLogonService(sys.Context, new MemoryLsa()).Enable("  ", "PC", "x").Success);
    }

    private sealed class Dialogs(bool answer) : IDialogService
    {
        public int Asked { get; private set; }
        public bool Confirm(string title, string message) { Asked++; return answer; }
        public void Info(string title, string message) { }
        public void Error(string title, string message) { }
        public string? PickOpenFile(string filter) => null;
        public string? PickSaveFile(string filter, string defaultName) => null;
        public void CopyText(string text) { }
    }

    private static OwnRiskViewModel Vm(FakeSystem sys, ILsaSecrets lsa, IDialogService dialogs) =>
        new(new CategoryTweaksViewModel("Por sua conta", "", "", sys.Tweaks, new ScoreService(sys.Context.Logger), dialogs, sys.Context.Logger, OwnRisk.IsOwnRisk),
            new AutoLogonService(sys.Context, lsa), new ShutUp10Service(sys.Context.Logger, true), new IsoBuilder(sys.Context), dialogs, sys.Context.Logger);

    [Fact]
    public async Task PaginaPedeDuasConfirmacoesEMostraOsSeisAjustes()
    {
        using var sys = new FakeSystem();
        var lsa = new MemoryLsa();
        var no = new Dialogs(false);
        var vm = Vm(sys, lsa, no);
        Assert.Equal(OwnRisk.Ids.Order(), vm.Tweaks.Items.Select(i => i.Tweak.Id).Order());

        await vm.EnableAutoLogonCommand.ExecuteAsync("senha");
        Assert.Empty(lsa.Secrets);

        var yes = new Dialogs(true);
        vm = Vm(sys, lsa, yes);
        vm.AutoLogonUser = "jogador";
        await vm.EnableAutoLogonCommand.ExecuteAsync("senha");
        Assert.Equal(2, yes.Asked);
        Assert.Equal("senha", lsa.Secrets[AutoLogonService.SecretName]);
        Assert.Contains("jogador", vm.AutoLogonStatus);

        await vm.DisableAutoLogonCommand.ExecuteAsync(null);
        Assert.Empty(lsa.Secrets);
        Assert.Equal("Entrada automática desligada.", vm.AutoLogonStatus);
    }

    // ---------- O&O ShutUp10++ ----------

    [Theory]
    [InlineData("CN=O&O Software GmbH, O=O&O Software GmbH, L=Berlin, C=DE", true)]
    [InlineData("CN=x, O=\"O&O Software GmbH\", C=DE", true)]
    [InlineData("CN=O&O Software GmbH, O=Outra Empresa, C=DE", false)]
    [InlineData("CN=O&O Software GmbH", false)]
    [InlineData(null, false)]
    public void SoAceitaAssinaturaDaOo(string? subject, bool expected) => Assert.Equal(expected, ShutUp10Service.IsOoSigner(subject));

    [Fact]
    public void ArquivoSemAssinaturaNuncaEAberto()
    {
        string file = Path.Combine(Path.GetTempPath(), $"gueibs-oosu-{Guid.NewGuid():N}.exe");
        File.WriteAllBytes(file, [0x4D, 0x5A, 0, 0]);
        try { Assert.False(ShutUp10Service.IsGenuine(file)); }
        finally { File.Delete(file); }
        Assert.False(ShutUp10Service.IsGenuine(file));
    }

    [Fact]
    public void ShutUp10SoDoEnderecoOficial()
    {
        var uri = new Uri(ShutUp10Service.DownloadUrl);
        Assert.Equal("https", uri.Scheme);
        Assert.Equal("dl5.oo-software.com", uri.Host);
    }

    [Fact]
    public async Task ShutUp10EmSimulacaoNaoBaixaNada()
    {
        var r = await new ShutUp10Service(new Logger(null), dryRun: true).OpenAsync();
        Assert.True(r.Simulated);
        Assert.Contains("seria baixado", r.Message);
    }

    // ---------- ISO ----------

    [Fact]
    public void ArquivoDeRespostasPulaOsRequisitosELiberaContaLocal()
    {
        var doc = XDocument.Parse(IsoBuilder.Autounattend());
        XNamespace u = "urn:schemas-microsoft-com:unattend";
        var paths = doc.Descendants(u + "Path").Select(p => p.Value).ToList();
        foreach (var v in new[] { "BypassTPMCheck", "BypassSecureBootCheck", "BypassRAMCheck" })
            Assert.Contains(paths, p => p.Contains(@"HKLM\SYSTEM\Setup\LabConfig", StringComparison.Ordinal) && p.Contains($"/v {v} ", StringComparison.Ordinal));
        Assert.Contains(paths, p => p.Contains("BypassNRO", StringComparison.Ordinal));
        Assert.Equal(["windowsPE", "specialize"], doc.Root!.Elements(u + "settings").Select(s => (string)s.Attribute("pass")!));
    }

    [Fact]
    public void OscdimgGeraBootBiosEUefi()
    {
        var args = IsoBuilder.OscdimgArgs(@"D:\trabalho", @"D:\novo.iso");
        Assert.Contains(@"-bootdata:2#p0,e,bD:\trabalho\boot\etfsboot.com#pEF,e,bD:\trabalho\efi\microsoft\boot\efisys.bin", args);
        Assert.Equal([@"D:\trabalho", @"D:\novo.iso"], args.TakeLast(2));
    }

    [Fact]
    public void PastaSemArquivosDoWindowsERecusada()
    {
        var dir = Directory.CreateTempSubdirectory("gueibs-iso-");
        try
        {
            Assert.Equal(@"boot\etfsboot.com", IsoBuilder.MissingFile(dir.FullName));
            foreach (var f in IsoBuilder.RequiredFiles)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir.FullName, f))!);
                File.WriteAllText(Path.Combine(dir.FullName, f), "x");
            }
            Assert.Equal(@"sources\install.wim", IsoBuilder.MissingFile(dir.FullName));
            File.WriteAllText(Path.Combine(dir.FullName, @"sources\install.esd"), "x");
            Assert.Null(IsoBuilder.MissingFile(dir.FullName));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task IsoEmSimulacaoNaoMontaNemGrava()
    {
        using var sys = new FakeSystem(dryRun: true);
        string iso = Path.Combine(Path.GetTempPath(), $"gueibs-{Guid.NewGuid():N}.iso");
        File.WriteAllText(iso, "x");
        try
        {
            var r = await new IsoBuilder(sys.Context).BuildAsync(iso, iso + ".novo.iso");
            Assert.True(r.Simulated);
            Assert.Contains("seria copiado", r.Message);
            Assert.Empty(sys.Processes.Calls);

            var same = await new IsoBuilder(sys.Context).BuildAsync(iso, iso);
            Assert.False(same.Success);
        }
        finally { File.Delete(iso); }
    }
}
