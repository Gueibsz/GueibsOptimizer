using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests;

/// <summary>3.6: serviços de outros fabricantes na Inicialização. Só regras puras e o registro de teste.</summary>
public sealed class InicializacaoServicosTests
{
    [Theory]
    [InlineData(2, 0x10, true)]   // próprio processo, Automático
    [InlineData(3, 0x10, true)]   // já em Manual (aparece desativado, para poder voltar)
    [InlineData(2, 0x20, true)]   // compartilhado
    [InlineData(4, 0x10, false)]  // Desativado: não é inicialização
    [InlineData(0, 0x01, false)]  // driver de kernel
    [InlineData(2, 0x01, false)]
    [InlineData(2, 0x50, false)]  // serviço por usuário
    [InlineData(2, 0x110, true)]  // interativo
    public void SoServicosDeProgramaAutomaticosOuManuais(int start, int type, bool expected) =>
        Assert.Equal(expected, ServiceStartup.IsKind(start, type));

    [Theory]
    [InlineData("TermService", "Remote Desktop Services")]
    [InlineData("Dnscache", "DNS Client")]
    [InlineData("wlansvc", "WLAN AutoConfig")]
    [InlineData("vgc", "vgc")]
    [InlineData("EasyAntiCheat_EOS", "EasyAntiCheat")]
    [InlineData("BEService", "BattlEye Service")]
    [InlineData("AvastSvc", "Avast Antivirus")]
    [InlineData("ekrn", "ESET Service Endpoint")]
    [InlineData("xyz", "Some Firewall Service")]
    [InlineData("mbamservice", "Malwarebytes Anti-Malware Service")]
    [InlineData("Parsec", "Parsec")]
    [InlineData("AnyDesk", "AnyDesk Service")]
    [InlineData("TeamViewer", "TeamViewer")]
    [InlineData("xyz", "Chrome Remote Desktop Service")]
    public void NuncaMostraProibidosSegurancaOuAntiCheat(string name, string display) =>
        Assert.True(ServiceStartup.Blocked(name, display));

    [Theory]
    [InlineData("NVDisplay.ContainerLocalSystem", "NVIDIA Display Container LS")]
    [InlineData("LGHUBUpdaterService", "LGHUB Updater Service")]
    [InlineData("AdobeARMservice", "Adobe Acrobat Update Service")]
    public void ProgramasComunsAparecem(string name, string display) => Assert.False(ServiceStartup.Blocked(name, display));

    [Theory]
    [InlineData("NVIDIA Corporation", @"C:\Program Files\NVIDIA\x.exe", true)]
    [InlineData("Microsoft Windows", @"C:\Windows\System32\svchost.exe", false)]
    [InlineData("Microsoft Corporation", @"C:\Program Files\Microsoft\Edge\edgeupdate.exe", false)]
    [InlineData(null, @"C:\Program Files\Sem Assinatura\svc.exe", true)]
    [InlineData(null, @"C:\Windows\System32\algo.exe", false)] // sem assinatura dentro do Windows: não arrisca
    [InlineData(null, null, false)]
    public void SoOutrosFabricantes(string? publisher, string? exe, bool expected) =>
        Assert.Equal(expected, ServiceStartup.IsThirdParty(publisher, exe, @"C:\Windows"));

    [Fact]
    public void IdDoServicoVoltaDoHistorico()
    {
        var item = new StartupItem(StartupSource.Service, "NVDisplay.ContainerLocalSystem", "NVIDIA", "x.exe", "HKLM", "NVIDIA", true);
        Assert.True(StartupIds.TryParse(item.BackupId, out var source, out var key));
        Assert.Equal((StartupSource.Service, "NVDisplay.ContainerLocalSystem"), (source, key));
        Assert.Equal("Serviço (vale no próximo início do Windows)", item.SourceText);
    }

    [Fact]
    public async Task DesativarPassaParaManualEDesfazerVoltaOValorExato()
    {
        // Registro em memória: nenhum serviço do Windows real é tocado.
        using var sys = new FakeSystem();
        var svc = new StartupService(sys.Context);
        string path = @"SYSTEM\CurrentControlSet\Services\GueibsTesteServico";
        sys.Registry.Seed(RegHive.LocalMachine, path, "Start", RegistryValueData.DWord(2));
        var item = new StartupItem(StartupSource.Service, "GueibsTesteServico", "Teste", "x.exe", "HKLM", "Fabricante", true);

        await svc.DisableAsync(item);
        Assert.Equal(RegistryValueData.DWord(3).Display(), sys.Registry.GetValue(RegHive.LocalMachine, path, "Start")!.Display());
        await svc.UndoAsync(item.BackupId);
        Assert.Equal(RegistryValueData.DWord(2).Display(), sys.Registry.GetValue(RegHive.LocalMachine, path, "Start")!.Display());
    }

    [Fact]
    public async Task DesfazerSemBackupVoltaParaAutomatico()
    {
        using var sys = new FakeSystem();
        var svc = new StartupService(sys.Context);
        string path = @"SYSTEM\CurrentControlSet\Services\GueibsTesteServico";
        sys.Registry.Seed(RegHive.LocalMachine, path, "Start", RegistryValueData.DWord(3));
        await svc.UndoAsync(StartupIds.Make(StartupSource.Service, "GueibsTesteServico"));
        Assert.Equal(RegistryValueData.DWord(2).Display(), sys.Registry.GetValue(RegHive.LocalMachine, path, "Start")!.Display());
    }
}
