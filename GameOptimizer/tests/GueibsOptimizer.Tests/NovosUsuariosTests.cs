using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Tests.Fakes;
using Microsoft.Win32;

namespace GueibsOptimizer.Tests;

/// <summary>
/// Formatação para novos usuários. A cópia e o Desfazer rodam numa subchave de teste em HKCU (apagada no fim),
/// nunca no perfil padrão real.
/// </summary>
public sealed class NovosUsuariosTests
{
    [Fact]
    public async Task PlanoSoTemValoresDeUsuarioDosAjustesAplicados()
    {
        using var sim = OsInfo.Simulate(26100);
        using var sys = new FakeSystem();
        await sys.Tweaks.Find("pref.dark-theme")!.ApplyAsync();
        await sys.Tweaks.Find("privacy.paint-ai-off")!.ApplyAsync(); // HKLM: não vai para o perfil de usuário

        var plan = DefaultProfileService.Plan(sys.Tweaks.All, (k, n) => sys.Registry.GetValue(RegHive.CurrentUser, k, n));

        Assert.NotEmpty(plan);
        Assert.All(plan, v => Assert.Equal("pref.dark-theme", v.TweakId));
        Assert.DoesNotContain(plan, v => v.TweakId == "pref.show-file-extensions"); // não aplicado
        Assert.DoesNotContain(plan, v => v.KeyPath.Contains("Paint"));
    }

    [Fact]
    public void CopiaEDesfazVoltamAoEstadoExato()
    {
        using var k = new TestRegistryKey();
        string backup = Path.Combine(Path.GetTempPath(), $"go-default-{Guid.NewGuid():N}.json");
        k.Write(@"A\B", "X", "antigo", RegistryValueKind.String);
        using var root = Registry.CurrentUser.CreateSubKey(k.Path, writable: true);
        var svc = new DefaultProfileService(new Logger(null), dryRun: false, backup);
        try
        {
            var plan = new List<ProfileValue>
            {
                new("t1", @"A\B", "X", RegistryValueData.DWord(1)),
                new("t2", @"C\D\E", "Y", RegistryValueData.DWord(0)),
            };
            Assert.Equal(2, svc.Copy(plan, root));
            Assert.Equal(RegistryValueKind.DWord, k.Kind(@"A\B", "X"));
            Assert.Equal(0, k.ReadRaw(@"C\D\E", "Y"));

            // Segunda cópia com outro valor: o original guardado continua sendo o da primeira vez.
            svc.Copy([new("t1", @"A\B", "X", RegistryValueData.DWord(2))], root);

            Assert.Equal(2, svc.Undo(root));
            Assert.Equal("antigo", k.ReadRaw(@"A\B", "X"));
            Assert.Equal(RegistryValueKind.String, k.Kind(@"A\B", "X"));
            Assert.False(k.KeyExists("C")); // chaves criadas do zero somem
            Assert.False(svc.HasBackup);
        }
        finally { File.Delete(backup); }
    }

    [Fact]
    public void SimulacaoNaoGravaNada()
    {
        using var k = new TestRegistryKey();
        string backup = Path.Combine(Path.GetTempPath(), $"go-default-{Guid.NewGuid():N}.json");
        using var root = Registry.CurrentUser.CreateSubKey(k.Path, writable: true);
        var svc = new DefaultProfileService(new Logger(null), dryRun: true, backup);
        Assert.Equal(0, svc.Copy([new("t1", @"A", "X", RegistryValueData.DWord(1))], root));
        Assert.False(k.KeyExists("A"));
        Assert.False(svc.HasBackup);
    }

    [Fact]
    public void ValorQueJaEstaIgualNaoEntraNoBackup()
    {
        using var k = new TestRegistryKey();
        string backup = Path.Combine(Path.GetTempPath(), $"go-default-{Guid.NewGuid():N}.json");
        k.Write("A", "X", 1, RegistryValueKind.DWord);
        using var root = Registry.CurrentUser.CreateSubKey(k.Path, writable: true);
        var svc = new DefaultProfileService(new Logger(null), dryRun: false, backup);
        Assert.Equal(0, svc.Copy([new("t1", "A", "X", RegistryValueData.DWord(1))], root));
        Assert.False(svc.HasBackup);
    }
}
