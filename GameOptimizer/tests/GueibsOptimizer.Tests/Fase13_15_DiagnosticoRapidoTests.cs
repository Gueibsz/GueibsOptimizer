using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests;

/// <summary>13.15: diagnóstico rápido (parser e regras; nada é lido do PC).</summary>
public sealed class Fase13_15_DiagnosticoRapidoTests
{
    [Fact]
    public void ParserComDiscosEValoresComoTexto()
    {
        var r = QuickDiagnosis.Parse("""
            {"cpuLimit":100,"wheaCorrected":0,"wheaFatal":0,"disksRead":true,
             "disks":[{"name":"NVMe SSD","health":"Healthy","wear":"3","readErrors":0,"temperature":41},
                      {"name":"HDD","health":"Warning","wear":null,"readErrors":12,"temperature":null}]}
            """);
        Assert.Equal(100, r.CpuPerformanceLimitPercent);
        Assert.Equal(2, r.Disks.Count);
        Assert.Equal(3, r.Disks[0].WearPercent);
    }

    [Fact]
    public void DiscoUnicoVemComoObjetoOuNulo()
    {
        var r = QuickDiagnosis.Parse("""{"cpuLimit":null,"wheaCorrected":null,"wheaFatal":null,"disksRead":false,"disks":[]}""");
        Assert.False(r.DisksRead);
        Assert.All(QuickDiagnosis.Evaluate(r), i => Assert.NotEqual(CheckStatus.Ok, i.Status));
    }

    [Theory]
    [InlineData(100.0, CheckStatus.Ok)]
    [InlineData(90.0, CheckStatus.Ok)]
    [InlineData(62.0, CheckStatus.Attention)]
    [InlineData(double.NaN, CheckStatus.Attention)]
    [InlineData(500.0, CheckStatus.Ok)]
    public void Cpu(double limit, CheckStatus expected) => Assert.Equal(expected, QuickDiagnosis.Cpu(limit).Status);

    [Fact]
    public void WheaGraveEErroCorrigidoEAtencao()
    {
        Assert.Equal(CheckStatus.Error, QuickDiagnosis.Whea(3, 1).Status);
        Assert.Equal(CheckStatus.Attention, QuickDiagnosis.Whea(3, 0).Status);
        Assert.Equal(CheckStatus.Ok, QuickDiagnosis.Whea(0, 0).Status);
        Assert.Equal(CheckStatus.Attention, QuickDiagnosis.Whea(null, 0).Status);
    }

    [Fact]
    public void DiscoComDefeitoEErroEAvisoEAtencao()
    {
        var items = QuickDiagnosis.Storage(new QuickReadings(100, 0, 0,
        [
            new("A", "Unhealthy", null, null, null),
            new("B", "Healthy", 95, null, null),
            new("C", "Healthy", 10, 0, null),
            new("D", "Healthy", double.NaN, 4, null),
        ], true)).ToList();
        Assert.Equal([CheckStatus.Error, CheckStatus.Attention, CheckStatus.Ok, CheckStatus.Attention], items.Select(i => i.Status));
        Assert.Contains("\nDesgaste informado pelo disco: 95%.", items[1].Detail);
    }

    [Fact]
    public void PainelMostraSoOQuePedeAtencaoComErrosPrimeiro()
    {
        var needs = QuickDiagnosis.Needs(QuickDiagnosis.Evaluate(new QuickReadings(60, 2, 1, [new("SSD", "Healthy", 1, 0, 30)], true)));
        Assert.Equal(CheckStatus.Error, needs[0].Status);
        Assert.DoesNotContain(needs, n => n.Status == CheckStatus.Ok);
    }

    [Fact]
    public void ScriptSoLe()
    {
        Assert.StartsWith("$ProgressPreference = 'SilentlyContinue'", QuickDiagnosis.Script);
        foreach (var bad in new[] { "Set-", "Remove-", "Clear-", "Repair-", "Optimize-", "Reset-" })
            Assert.DoesNotContain(bad, QuickDiagnosis.Script);
    }
}
