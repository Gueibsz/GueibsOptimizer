using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests;

/// <summary>--apply-profile: aplica um perfil sem janela. Sistema falso (registro em memória).</summary>
public sealed class CliSilenciosaTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"go-cli-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void ArgumentosSaoLidos()
    {
        var o = CommandLineOptions.Parse(["--apply-profile", "Competitivo", "--no-restore-point", "--dry-run"]);
        Assert.Equal("Competitivo", o.ApplyProfile);
        Assert.True(o.NoRestorePoint);
        Assert.True(o.DryRun);
        Assert.Empty(o.Unknown);
        Assert.Equal(string.Empty, CommandLineOptions.Parse(["--apply-profile"]).ApplyProfile);
        Assert.Null(CommandLineOptions.Parse([]).ApplyProfile);
    }

    private (SilentProfileCli Cli, StringWriter Out, FakeSystem Sys) Create(bool restoreOk = true, bool dryRun = false)
    {
        var sys = new FakeSystem(dryRun);
        var output = new StringWriter();
        var profiles = new ProfileService(sys.Tweaks, sys.Context.Logger, _dir);
        var cli = new SilentProfileCli(profiles, sys.Tweaks, new ScoreService(sys.Context.Logger),
            new FakeRestorePoints(restoreOk), sys.Context.Logger, output, dryRun);
        return (cli, output, sys);
    }

    [Fact]
    public async Task PerfilInexistenteDevolve2EListaOsPerfis()
    {
        var (cli, output, sys) = Create();
        using var _ = sys;
        Assert.Equal(SilentExit.ProfileNotFound, await cli.RunAsync("nao-existe", createRestorePoint: true));
        Assert.Contains("Perfis disponíveis", output.ToString());
    }

    [Fact]
    public async Task AplicaPeloNomeEDepoisNaoHaNadaAFazer()
    {
        var (cli, output, sys) = Create();
        using var _ = sys;
        var before = sys.Snapshot();
        Assert.Equal(SilentExit.Ok, await cli.RunAsync("competitivo", createRestorePoint: true));
        Assert.NotEqual(before, sys.Snapshot());
        Assert.Contains("aplicado", output.ToString());
        // Segunda vez: o sistema já está como no perfil.
        Assert.Equal(SilentExit.Ok, await cli.RunAsync("Competitivo", createRestorePoint: true));
        Assert.Contains("já está exatamente como neste perfil", output.ToString());
    }

    [Fact]
    public async Task PontoDeRestauracaoFalhouNadaMuda()
    {
        var (cli, output, sys) = Create(restoreOk: false);
        using var _ = sys;
        var before = sys.Snapshot();
        Assert.Equal(SilentExit.RestorePointFailed, await cli.RunAsync("Competitivo", createRestorePoint: true));
        Assert.Equal(before, sys.Snapshot());
        Assert.Contains("--no-restore-point", output.ToString());
    }

    [Fact]
    public async Task SemPontoDeRestauracaoQuandoPedido()
    {
        var (cli, _, sys) = Create(restoreOk: false);
        using var __ = sys;
        Assert.Equal(SilentExit.Ok, await cli.RunAsync("Competitivo", createRestorePoint: false));
    }

    [Fact]
    public async Task SimulacaoSoMostraOPlano()
    {
        var (cli, output, sys) = Create(dryRun: true);
        using var _ = sys;
        var before = sys.Snapshot();
        Assert.Equal(SilentExit.Ok, await cli.RunAsync("Competitivo", createRestorePoint: true));
        Assert.Equal(before, sys.Snapshot());
        Assert.Contains("seriam aplicados", output.ToString());
    }

    [Fact]
    public async Task ArquivoComCampoDesconhecidoERecusado()
    {
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "estranho.gopro");
        File.WriteAllText(file, """{"name":"X","description":"","tweaks":[],"comando":"del"}""");
        var (cli, output, sys) = Create();
        using var _ = sys;
        Assert.Equal(SilentExit.ProfileNotFound, await cli.RunAsync(file, createRestorePoint: false));
        Assert.Contains("recusado", output.ToString());
    }
}
