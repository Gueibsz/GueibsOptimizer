using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>Linha de RAM liberada no fim do Boost: valor medido (antes e depois), simulação dita como simulação e textos traduzidos.</summary>
[Collection("Localization")]
public class BoostRamLiberadaTests
{
    private const ulong Gb = 1024UL * 1024 * 1024;

    [Fact]
    public void UsaADiferencaMedida()
    {
        var r = new MemoryCleanResult(4 * Gb, 5 * Gb, 16 * Gb, 30, Simulated: false);
        Assert.Equal($"RAM liberada (medida): {MemoryCleanResult.FormatBytes(Gb)}. O Windows volta a usar a memória livre conforme precisa.", HomeViewModel.BoostRamText(r));
    }

    [Fact]
    public void MemoriaQueNaoSubiuEZeroNuncaNegativo()
    {
        var r = new MemoryCleanResult(5 * Gb, 4 * Gb, 16 * Gb, 30, Simulated: false);
        Assert.Contains("0 MB", HomeViewModel.BoostRamText(r));
    }

    [Fact]
    public void SimulacaoNaoFingeQueLiberou()
    {
        var r = new MemoryCleanResult(4 * Gb, 4 * Gb, 16 * Gb, 0, Simulated: true);
        Assert.Equal("Simulação: a memória RAM não foi liberada.", HomeViewModel.BoostRamText(r));
        // O próprio serviço em --dry-run não esvazia nada.
        var dry = new MemoryCleanerService(new Logger(null), dryRun: true).Clean();
        Assert.True(dry.Simulated);
        Assert.Equal(0, dry.ProcessesTrimmed);
    }

    [Theory]
    [InlineData(LocalizationService.English, "RAM freed (measured)")]
    [InlineData(LocalizationService.Spanish, "RAM liberada (medida)")]
    public void TextoTraduzido(string lang, string start)
    {
        var l = LocalizationService.Instance;
        l.SetLanguage(lang);
        try
        {
            string text = l.T(HomeViewModel.BoostRamText(new MemoryCleanResult(4 * Gb, 5 * Gb, 16 * Gb, 30, false)));
            Assert.StartsWith(start, text);
            Assert.DoesNotContain("conforme precisa", text);
        }
        finally { l.SetLanguage(LocalizationService.Portuguese); }
    }

    [Fact]
    public void BoostLiberaRamSoDepoisDaComparacao()
    {
        string vm = Regressao.Repo.Read("ViewModels", "HomeViewModel.cs");
        int comparison = vm.IndexOf("await ShowComparisonAsync(snapshotBefore);", StringComparison.Ordinal);
        int ram = vm.IndexOf("BoostRamText(await _dash.Memory.CleanAsync())", StringComparison.Ordinal);
        Assert.True(comparison > 0 && ram > comparison, "a RAM liberada entraria na comparação de antes e depois do Boost");
    }
}
