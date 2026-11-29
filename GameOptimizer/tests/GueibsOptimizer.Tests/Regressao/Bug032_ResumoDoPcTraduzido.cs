using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>BUG-032: o resumo "PC reconhecido" do Painel ficava em português no inglês e no espanhol.</summary>
[Collection("Localization")]
public class Bug032_ResumoDoPcTraduzido
{
    private static HardwareProfile Profile(int ramSpeed, bool laptop) => new(
        HardwareNameParser.ParseCpu("Intel(R) Core(TM) i7-8700 CPU @ 3.20GHz"), 6, 12, 4600,
        HardwareNameParser.ParseGpu("NVIDIA GeForce GTX 1660 SUPER"), 6UL << 30, "32.0", false, laptop,
        16UL << 30, ramSpeed, PcTier.Medio, [], []);

    [Theory]
    [InlineData(LocalizationService.English, 2666, false, "Intel Core i7-8700 (gen 8) · 6 cores / 12 threads · NVIDIA GeForce GTX 1660 SUPER 6 GB · 16 GB of RAM at 2666 MT/s · Desktop")]
    [InlineData(LocalizationService.English, 0, true, "Intel Core i7-8700 (gen 8) · 6 cores / 12 threads · NVIDIA GeForce GTX 1660 SUPER 6 GB · 16 GB of RAM · Laptop")]
    [InlineData(LocalizationService.Spanish, 2666, false, "Intel Core i7-8700 (8.ª generación) · 6 núcleos / 12 hilos · NVIDIA GeForce GTX 1660 SUPER 6 GB · 16 GB de RAM a 2666 MT/s · Sobremesa")]
    public void ResumoSaiTraduzido(string lang, int ramSpeed, bool laptop, string expected)
    {
        var summary = Profile(ramSpeed, laptop).Summary;
        var l = LocalizationService.Instance;
        try
        {
            l.SetLanguage(lang);
            Assert.Equal(expected, LocalizationService.Tr(summary));
        }
        finally { l.SetLanguage(LocalizationService.Portuguese); }
    }
}
