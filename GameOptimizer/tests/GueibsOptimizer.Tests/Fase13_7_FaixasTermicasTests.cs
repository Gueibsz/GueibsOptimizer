using System.IO;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests;

/// <summary>13.7: faixas térmicas (lógica pura; nenhum sensor real é lido).</summary>
public sealed class Fase13_7_FaixasTermicasTests
{
    private static ThermalFile F => ThermalRanges.Default;

    [Theory]
    [InlineData("cpu", "AMD Ryzen 7 7800X3D", 89.0)]
    [InlineData("cpu", "AMD Ryzen 9 7950X3D", 89.0)]
    [InlineData("cpu", "AMD Ryzen 9 9950X", 95.0)]
    [InlineData("cpu", "AMD Ryzen 7 9800X3D", 95.0)]
    [InlineData("cpu", "AMD Ryzen 5 7600", 95.0)]
    [InlineData("cpu", "Intel Core i9-14900K", 100.0)]
    [InlineData("gpu", "NVIDIA GeForce RTX 4070 SUPER", 90.0)]
    [InlineData("storage", "Samsung SSD 990 PRO 2TB", 70.0)]
    [InlineData("storage", "WDC WD10EZEX-08WN4A0", 60.0)]
    [InlineData("storage", "ST2000DM008-2FR102", 60.0)]
    public void ModeloAchaOLimiteDoFabricante(string kind, string name, double limit) =>
        Assert.Equal(limit, ThermalRanges.Find(F, kind, name)?.LimitC);

    [Theory]
    [InlineData("cpu", "AMD Ryzen 7 7840HS")]
    [InlineData("cpu", "Intel Core i7-12700K")]
    [InlineData("gpu", "AMD Radeon RX 7900 XTX")]
    [InlineData("storage", "Kingston NV2 1TB")]
    public void SemReferenciaConfirmadaFicaNulo(string kind, string name) =>
        Assert.Null(ThermalRanges.Find(F, kind, name)?.LimitC);

    [Theory]
    [InlineData(70, ThermalLevel.Ideal)]
    [InlineData(80, ThermalLevel.Ideal)]
    [InlineData(81, ThermalLevel.Attention)]
    [InlineData(90, ThermalLevel.Attention)]
    [InlineData(91, ThermalLevel.Danger)]
    public void Classificacao(double temp, ThermalLevel expected) =>
        Assert.Equal(expected, ThermalRanges.Classify(temp, 95, F.Bands));

    [Fact]
    public void SemLimiteOuValorInvalidoESemReferencia()
    {
        Assert.Equal(ThermalLevel.NoReference, ThermalRanges.Classify(80, null, F.Bands));
        Assert.Equal(ThermalLevel.NoReference, ThermalRanges.Classify(double.NaN, 95, F.Bands));
    }

    [Fact]
    public void ArquivoTemFonteParaTodoLimiteESemRepetidos()
    {
        Assert.Equal(F.Ranges.Count, F.Ranges.Select(r => r.Id).Distinct().Count());
        Assert.All(F.Ranges.Where(r => r.LimitC is not null), r => Assert.StartsWith("https://", r.Source));
    }

    [Theory]
    [InlineData("""{"version":1,"notes":"","bands":{"idealMargin":15,"attentionMargin":5},"load":{"cpuPercent":50,"cpuSeconds":10,"gpuPercent":50},"ranges":[],"extra":1}""")]
    [InlineData("""{"version":1,"notes":"","bands":{"idealMargin":15,"attentionMargin":5},"load":{"cpuPercent":50,"cpuSeconds":10,"gpuPercent":50},"ranges":[{"id":"a","kind":"cpu","pattern":".","limitC":95,"source":null,"note":"x"}]}""")]
    [InlineData("""{"version":1,"notes":"","bands":{"idealMargin":15,"attentionMargin":5},"load":{"cpuPercent":50,"cpuSeconds":10,"gpuPercent":50},"ranges":[{"id":"a","kind":"cpu","pattern":".","limitC":null,"source":null,"note":"x"},{"id":"a","kind":"gpu","pattern":".","limitC":null,"source":null,"note":"x"}]}""")]
    [InlineData("""{"version":1,"notes":"","bands":{"idealMargin":15,"attentionMargin":5},"load":{"cpuPercent":50,"cpuSeconds":10,"gpuPercent":50},"ranges":[{"id":"a","kind":"psu","pattern":".","limitC":null,"source":null,"note":"x"}]}""")]
    public void ArquivoInvalidoERecusado(string json) => Assert.Throws<InvalidDataException>(() => ThermalRanges.Parse(json));

    [Fact]
    public void SoSobCargaCpuPor10sOuGpu()
    {
        var gate = new ThermalLoadGate(F.Load);
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0);
        Assert.False(gate.Update(t0, 90, 10));
        Assert.False(gate.Update(t0.AddSeconds(9), 90, 10));
        Assert.True(gate.Update(t0.AddSeconds(10), 90, 10));
        Assert.False(gate.Update(t0.AddSeconds(11), 20, 10)); // caiu: zera
        Assert.False(gate.Update(t0.AddSeconds(15), 90, 10));
        Assert.True(gate.Update(t0.AddSeconds(16), 10, 60));   // GPU acima de 50% basta
        Assert.False(gate.Update(t0.AddSeconds(17), float.NaN, float.NaN));
    }

    [Fact]
    public void LinhaMostraNivelLimiteESensor()
    {
        var snap = new HardwareSnapshot(DateTime.Now,
        [
            new HardwareGroup("AMD Ryzen 7 7800X3D", HardwareKind.Cpu,
                [new("AMD Ryzen 7 7800X3D", HardwareKind.Cpu, "Core (Tctl/Tdie)", "Temperature", 82f)]),
            new HardwareGroup("Kingston NV2", HardwareKind.Storage,
                [new("Kingston NV2", HardwareKind.Storage, "Temperature", "Temperature", 50f)]),
        ]);
        var lines = ThermalRanges.Describe(F, snap);
        Assert.Equal("CPU: 82 °C · Atenção (limite do fabricante 89 °C) · sensor: Core (Tctl/Tdie)", lines[0]);
        Assert.Equal("Kingston NV2: 50 °C · sem referência do fabricante · sensor: Temperature", lines[1]);
    }
}
