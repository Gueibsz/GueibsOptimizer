using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>13.5: app da NVIDIA (somente leitura; processos simulados).</summary>
public sealed class Fase13_5_AppNvidiaTests
{
    [Fact]
    public void CpuEmPorcentagemDoPcInteiroEProcessoQueFechouSai()
    {
        var before = new List<NvProcessSample> { new(1, "NVIDIA app", TimeSpan.FromSeconds(10), 100 << 20), new(2, "nvcontainer", TimeSpan.Zero, 50 << 20) };
        var after = new List<NvProcessSample> { new(1, "NVIDIA app", TimeSpan.FromSeconds(11), 120 << 20), new(3, "novo", TimeSpan.Zero, 1) };
        var u = NvidiaApp.Usage(before, after, TimeSpan.FromSeconds(5), 4);
        var app = Assert.Single(u);
        Assert.Equal(5.0, app.CpuPercent, 3); // 1 s de CPU em 5 s × 4 núcleos
        Assert.Equal(120, app.MemoryMb, 3);
    }

    [Fact]
    public void PidReaproveitadoPorOutroProcessoNaoConta() =>
        Assert.Empty(NvidiaApp.Usage([new(1, "a", TimeSpan.Zero, 1)], [new(1, "b", TimeSpan.FromSeconds(9), 1)], TimeSpan.FromSeconds(1), 1));

    [Theory]
    [InlineData(@"C:\Program Files\NVIDIA Corporation\NVIDIA app\CEF\NVIDIA app.exe", true)]
    [InlineData(@"C:\Program Files\NVIDIA Corporation\Display.NvContainer\NVDisplay.Container.exe", false)]
    [InlineData(null, false)]
    public void ReconhecePelaPasta(string? path, bool expected) => Assert.Equal(expected, NvidiaApp.IsAppPath(path));

    [Fact]
    public void GuiaNaoPrometeGanho()
    {
        Assert.Equal(7, NvidiaApp.Guide.Count);
        foreach (var g in NvidiaApp.Guide)
            foreach (var text in new[] { g.WhatItDoes, g.WhenItHelps, g.Risk })
            {
                Assert.DoesNotMatch(@"\+\s?\d+\s?%", text);
                Assert.DoesNotContain("garant", text, StringComparison.OrdinalIgnoreCase);
            }
    }

    [Fact]
    public async Task SemProcessoDizSeEstaInstalado()
    {
        var vm = new NvidiaAppViewModel(new Logger(null)) { Read = () => [], IsInstalled = () => true };
        await vm.MeasureCommand.ExecuteAsync(null);
        Assert.Contains("instalado, mas nenhum processo", Assert.Single(vm.Lines));
    }

    [Fact]
    public async Task MedeEApontaOGAssist()
    {
        int call = 0;
        var vm = new NvidiaAppViewModel(new Logger(null))
        {
            Window = TimeSpan.FromMilliseconds(10),
            Read = () => call++ == 0
                ? [(new NvProcessSample(1, "G-Assist", TimeSpan.Zero, 1 << 20), @"C:\Program Files\NVIDIA Corporation\NVIDIA app\G-Assist\g.exe")]
                : [(new NvProcessSample(1, "G-Assist", TimeSpan.Zero, 2 << 20), @"C:\Program Files\NVIDIA Corporation\NVIDIA app\G-Assist\g.exe")]
        };
        await vm.MeasureCommand.ExecuteAsync(null);
        Assert.Contains(vm.Lines, l => l.StartsWith("Um processo do G-Assist"));
        Assert.True(SafeLinks.IsAllowed(NvidiaAppViewModel.GAssistPage, SafeLinks.Parse(SafeLinks.ReadEmbedded("sources.json"))));
    }
}
