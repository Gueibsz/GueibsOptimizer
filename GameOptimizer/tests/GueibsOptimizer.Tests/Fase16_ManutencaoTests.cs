using System.Text;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;
using Microsoft.Win32;
using Xunit;

namespace GueibsOptimizer.Tests;

/// <summary>16.5: ponto de restauração sem o limite de 24 h, armazenamento reservado e backup automático do registro.</summary>
public class Fase16_ManutencaoTests
{
    private const string Name = RestoreFrequencyOverride.ValueName;

    [Fact]
    public void LimiteSemValorEZeradoEApagadoNoFim()
    {
        using var key = new TestRegistryKey();
        key.Write("", "outro", 1, RegistryValueKind.DWord);
        using (var o = RestoreFrequencyOverride.Begin(Registry.CurrentUser, key.Path, null))
        {
            Assert.True(o.Active);
            Assert.Equal(0, key.ReadRaw("", Name));
        }
        Assert.Null(key.ReadRaw("", Name));
    }

    [Fact]
    public void LimiteVoltaAoValorETipoDeAntes()
    {
        using var key = new TestRegistryKey();
        key.Write("", Name, 1440, RegistryValueKind.DWord);
        using (RestoreFrequencyOverride.Begin(Registry.CurrentUser, key.Path, null))
            Assert.Equal(0, key.ReadRaw("", Name));
        Assert.Equal(1440, key.ReadRaw("", Name));
        Assert.Equal(RegistryValueKind.DWord, key.Kind("", Name));
    }

    [Fact]
    public void LimiteGravadoComOutroTipoVoltaComOMesmoTipo()
    {
        using var key = new TestRegistryKey();
        key.Write("", Name, "60", RegistryValueKind.String);
        using (RestoreFrequencyOverride.Begin(Registry.CurrentUser, key.Path, null)) { }
        Assert.Equal("60", key.ReadRaw("", Name));
        Assert.Equal(RegistryValueKind.String, key.Kind("", Name));
    }

    [Fact]
    public void LimiteJaZeradoOuChaveAusenteNaoMexeEmNada()
    {
        using var key = new TestRegistryKey();
        key.Write("", Name, 0, RegistryValueKind.DWord);
        using (var o = RestoreFrequencyOverride.Begin(Registry.CurrentUser, key.Path, null)) Assert.False(o.Active);
        Assert.Equal(0, key.ReadRaw("", Name));

        using (var o = RestoreFrequencyOverride.Begin(Registry.CurrentUser, key.Combine("nao-existe"), null)) Assert.False(o.Active);
        Assert.False(key.KeyExists("nao-existe"));
    }

    [Theory]
    [InlineData("Reserved storage is enabled.", true)]
    [InlineData("Reserved storage is disabled.", false)]
    [InlineData("Estado do armazenamento reservado : Desabilitado", false)]
    [InlineData("O armazenamento reservado está habilitado.", true)]
    [InlineData("El almacenamiento reservado está deshabilitado.", false)]
    [InlineData("Herramienta Administración y mantenimiento\r\nVersión: 10.0", null)]
    [InlineData("", null)]
    public void EstadoDoArmazenamentoReservadoEmTresIdiomas(string output, bool? expected) =>
        Assert.Equal(expected, ReservedStorageService.ParseState(output));

    [Fact]
    public void ComandosDoArmazenamentoReservadoSaoFixos()
    {
        Assert.Equal(["/Online", "/Get-ReservedStorageState"], ReservedStorageService.GetArgs);
        Assert.Equal(["/Online", "/Set-ReservedStorageState", "/State:Disabled"], ReservedStorageService.SetArgs(false));
        Assert.Equal(["/Online", "/Set-ReservedStorageState", "/State:Enabled"], ReservedStorageService.SetArgs(true));
    }

    private sealed class DismFake(int exitCode, string output) : IProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];
        public Task<ShellResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, Encoding? outputEncoding, CancellationToken ct)
        {
            Assert.Equal("DISM.exe", fileName);
            Calls.Add(arguments);
            return Task.FromResult(new ShellResult(exitCode, output, string.Empty, false));
        }
    }

    [Fact]
    public async Task DesligarGuardaOEstadoAnteriorEDesfazerReliga()
    {
        using var key = new TestRegistryKey();
        var fake = new DismFake(0, "Reserved storage is enabled.");
        var ctx = new TweakContext(key.Logger, key.Store, dryRun: false, processes: fake);
        var svc = new ReservedStorageService(ctx);

        Assert.True(await svc.ReadAsync());
        var r = await svc.SetAsync(false, previous: true);
        Assert.True(r.Success);
        Assert.Equal("True", key.Store.ForTweak(ReservedStorageService.UndoId).Single().CustomValue);

        await svc.UndoAsync(ReservedStorageService.UndoId);
        Assert.Equal(ReservedStorageService.SetArgs(true), fake.Calls[^1]);
        Assert.Empty(key.Store.ForTweak(ReservedStorageService.UndoId));
    }

    [Fact]
    public async Task SemMudancaRealOuComFalhaNadaVaiParaODesfazer()
    {
        using var key = new TestRegistryKey();
        var ctx = new TweakContext(key.Logger, key.Store, dryRun: false, processes: new DismFake(0, ""));
        var svc = new ReservedStorageService(ctx);
        await svc.SetAsync(false, previous: false);
        await svc.SetAsync(false, previous: null);
        Assert.Empty(key.Store.ForTweak(ReservedStorageService.UndoId));

        var failing = new ReservedStorageService(new TweakContext(key.Logger, key.Store, dryRun: false, processes: new DismFake(87, "")));
        var r = await failing.SetAsync(false, previous: true);
        Assert.False(r.Success);
        Assert.Contains("87", r.Message);
        Assert.Empty(key.Store.ForTweak(ReservedStorageService.UndoId));
    }

    [Fact]
    public async Task EmSimulacaoODismNaoRodaEOTextoDizSeria()
    {
        using var key = new TestRegistryKey();
        var fake = new DismFake(0, "");
        var svc = new ReservedStorageService(new TweakContext(key.Logger, key.Store, dryRun: true, processes: fake));
        var r = await svc.SetAsync(false, previous: true);
        Assert.True(r.Simulated);
        Assert.Contains("seria", r.Message);
        Assert.Empty(fake.Calls);
        Assert.Empty(key.Store.ForTweak(ReservedStorageService.UndoId));
    }

    [Fact]
    public void RestauracaoConheceOArmazenamentoReservado()
    {
        using var key = new TestRegistryKey();
        var svc = new ReservedStorageService(key.CreateContext(dryRun: true));
        Assert.True(svc.CanUndo(ReservedStorageService.UndoId));
        Assert.False(svc.CanUndo("feature:NetFx3"));
    }

    [Fact]
    public void BackupDoRegistroUsaOValorDocumentadoForaDoBoost()
    {
        using var key = new TestRegistryKey();
        var t = DeclarativeTweakLoader.LoadDefault(key.CreateContext(dryRun: true), []).Single(x => x.Id == "windows.registry-backup");
        Assert.False(t.InBoost);
        Assert.Equal(0, t.Points);
        var reg = t.Definition.Registry.Single();
        Assert.Equal("HKLM", reg.Hive);
        Assert.Equal("EnablePeriodicBackup", reg.Name);
        Assert.Equal(1, reg.Value.GetInt32());
    }
}
