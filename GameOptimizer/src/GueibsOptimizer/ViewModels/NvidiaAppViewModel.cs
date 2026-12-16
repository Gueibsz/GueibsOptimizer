using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

/// <summary>13.5: cartão "App da NVIDIA" (somente leitura) e o guia de configurações globais.</summary>
public sealed partial class NvidiaAppViewModel(Logger logger) : ObservableObject
{
    public const string GAssistPage = "https://www.nvidia.com/en-us/software/nvidia-app/g-assist/";

    /// <summary>Leitura dos processos; os testes trocam.</summary>
    public Func<IReadOnlyList<(NvProcessSample Sample, string? Path)>> Read { get; init; } = NvidiaApp.Read;
    public Func<bool> IsInstalled { get; init; } = () => Directory.Exists(NvidiaApp.DefaultFolder);
    public TimeSpan Window { get; init; } = TimeSpan.FromSeconds(5);

    public IReadOnlyList<NvidiaGuideItem> Guide => NvidiaApp.Guide;
    public ObservableCollection<string> Lines { get; } = [];
    [ObservableProperty] private bool _isMeasuring;

    [RelayCommand]
    private async Task MeasureAsync()
    {
        if (IsMeasuring) return;
        IsMeasuring = true;
        Lines.Clear();
        try
        {
            var first = Read();
            if (first.Count == 0)
            {
                Lines.Add(IsInstalled()
                    ? "O app da NVIDIA está instalado, mas nenhum processo dele está aberto agora."
                    : "O app da NVIDIA não foi encontrado na pasta padrão e nenhum processo dele está aberto.");
                return;
            }
            Lines.Add("Medindo por 5 segundos...");
            var start = DateTime.UtcNow;
            await Task.Delay(Window);
            var second = Read();
            var usage = NvidiaApp.Usage(first.Select(x => x.Sample).ToList(), second.Select(x => x.Sample).ToList(),
                DateTime.UtcNow - start, Environment.ProcessorCount);
            Lines.Clear();
            Lines.Add($"Processos do app da NVIDIA abertos: {usage.Count}.");
            foreach (var u in usage) Lines.Add($"• {u.Name}: CPU {u.CpuPercent:0.0}% · memória {u.MemoryMb:0} MB");
            Lines.Add($"Total: CPU {usage.Sum(u => u.CpuPercent):0.0}% · memória {usage.Sum(u => u.MemoryMb):0} MB. O uso de GPU por processo não é medido.");
            bool gAssist = second.Any(x => NvidiaApp.LooksLikeGAssist(x.Sample.Name, x.Path));
            Lines.Add(gAssist
                ? "Um processo do G-Assist (assistente de IA da NVIDIA) está aberto."
                : "Nenhum processo com o nome do G-Assist foi encontrado (a NVIDIA não publica os nomes dos processos).");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Lines.Clear();
            Lines.Add("Não foi possível ler os processos. Detalhes no log.");
            logger.Error("App da NVIDIA", ex);
        }
        finally { IsMeasuring = false; }
    }

    [RelayCommand]
    private void OpenGAssistPage() => SafeLinks.Open(GAssistPage, logger);
}
