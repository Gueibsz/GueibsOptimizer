using GueibsOptimizer.Models;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests;

/// <summary>Gráficos de disco e rede do monitor ao vivo: cálculo puro com leituras falsas (nada do PC real).</summary>
public class DiscoERedeAoVivoTests
{
    private static HardwareReading Disk(string hw, string sensor, string type, float? value) =>
        new(hw, HardwareKind.Storage, sensor, type, value);

    [Fact]
    public void AtividadeEDoDiscoMaisOcupado()
    {
        var readings = new[]
        {
            Disk("SSD", "Total Activity", "Load", 12),
            Disk("HDD", "Total Activity", "Load", 87.5f),
            Disk("HDD", "Used Space", "Load", 99), // espaço usado não é atividade
            new HardwareReading("CPU", HardwareKind.Cpu, "Total Activity", "Load", 100)
        };
        Assert.Equal(87.5f, HardwareSummary.DiskActivity(readings));
    }

    [Fact]
    public void AtividadeForaDoIntervaloEDescartadaOuLimitada()
    {
        Assert.Null(HardwareSummary.DiskActivity([Disk("SSD", "Total Activity", "Load", float.NaN)]));
        Assert.Null(HardwareSummary.DiskActivity([Disk("SSD", "Total Activity", "Load", null)]));
        Assert.Null(HardwareSummary.DiskActivity([]));
        Assert.Equal(100f, HardwareSummary.DiskActivity([Disk("SSD", "Total Activity", "Load", 140)]));
    }

    [Fact]
    public void RedeUsaADiferencaEntreLeituras()
    {
        var t0 = new DateTime(2026, 11, 29, 18, 0, 0);
        var reads = new Queue<IReadOnlyList<AdapterCounters>>(
        [
            [new("eth", 1_000_000, 500_000), new("wifi", 0, 0)],
            [new("eth", 13_500_000, 1_750_000), new("wifi", 250_000, 0)]
        ]);
        var sampler = new NetworkRateSampler(() => reads.Dequeue());
        Assert.Null(sampler.Sample(t0)); // primeira leitura: ainda sem diferença
        var r = sampler.Sample(t0.AddSeconds(2));
        Assert.NotNull(r);
        Assert.Equal(50.0, r!.Value.DownMbps, 6); // 12,5 MB em 2 s = 50 Mbps (o adaptador mais usado)
        Assert.Equal(5.0, r.Value.UpMbps, 6);
    }

    [Fact]
    public void ContadorQueVoltouOuAdaptadorNovoNaoViraVelocidadeFalsa()
    {
        var previous = new Dictionary<string, AdapterCounters> { ["eth"] = new("eth", 9_000_000_000, 9_000_000_000) };
        var r = NetworkRateSampler.Rates(previous, [new("eth", 100, 100), new("novo", 5_000_000_000, 5_000_000_000)], 1);
        Assert.Equal((0.0, 0.0), r);
        Assert.Null(NetworkRateSampler.Rates(previous, [], 0));
        Assert.Null(NetworkRateSampler.Rates(previous, [], double.NaN));
    }
}
