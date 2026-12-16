using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests;

/// <summary>13.14: botão manual da lista de espera. Leitura e esvaziamento falsos: nada mexe na memória real.</summary>
public sealed class Fase13_14_ListaDeEsperaManualTests
{
    private const ulong G = 1024UL * 1024 * 1024;

    [Fact]
    public void UmaVezPorCliqueComAntesEDepoisMedidos()
    {
        int reads = 0, purges = 0;
        var r = ManualStandbyPurge.Run(() => reads++ == 0 ? new MemoryLists(1 * G, 6 * G, 16 * G) : new MemoryLists(7 * G, 0, 16 * G),
            () => { purges++; return true; }, dryRun: false, new Logger(null));
        Assert.Equal(1, purges);
        string text = ManualStandbyPurge.Describe(r);
        Assert.StartsWith("Em espera: 6", text);
        Assert.Contains("→ 0", text);
        Assert.Contains("livre: 1", text);
        Assert.Contains("→ 7", text);
        Assert.Contains("(medido)", text);
    }

    [Fact]
    public void SimulacaoNaoEsvazia()
    {
        bool purged = false;
        var r = ManualStandbyPurge.Run(() => null, () => purged = true, dryRun: true, new Logger(null));
        Assert.False(purged);
        Assert.StartsWith("Simulação", ManualStandbyPurge.Describe(r));
    }

    [Fact]
    public void FalhaDizQuePrecisaDeAdministrador()
    {
        var r = ManualStandbyPurge.Run(() => new MemoryLists(1, 1, 1), () => false, dryRun: false, new Logger(null));
        Assert.Contains("administrador", ManualStandbyPurge.Describe(r));
    }
}
