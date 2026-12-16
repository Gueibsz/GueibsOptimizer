using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

/// <summary>13.3: "Diagnóstico de disco" (somente leitura) na Manutenção.</summary>
public sealed partial class WindowsViewModel
{
    /// <summary>Medição real; os testes trocam.</summary>
    public Func<TimeSpan, CancellationToken, Task<DiskDiagnosisResult>>? MeasureDisk { get; set; }

    public ObservableCollection<string> DiskLines { get; } = [];
    [ObservableProperty] private bool _isMeasuringDisk;
    [ObservableProperty] private bool _diskSuggestsSearchSettings;

    [RelayCommand]
    private async Task MeasureDiskAsync()
    {
        if (IsMeasuringDisk || MeasureDisk is null) return;
        IsMeasuringDisk = true;
        DiskSuggestsSearchSettings = false;
        DiskLines.Clear();
        DiskLines.Add("Medindo o disco por 10 segundos...");
        try
        {
            var r = await MeasureDisk(TimeSpan.FromSeconds(10), CancellationToken.None);
            DiskLines.Clear();
            foreach (var l in r.Lines) DiskLines.Add(l);
            if (r.Top.Count > 0)
            {
                DiskLines.Add("Programas que mais usaram o disco:");
                foreach (var p in r.Top) DiskLines.Add($"• {p.Name}: {p.Bytes / 1048576.0:0.0} MB");
            }
            DiskSuggestsSearchSettings = r.Culprit == DiskCulprit.SearchIndexer;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            DiskLines.Clear();
            DiskLines.Add("Não foi possível medir o disco. Detalhes no log.");
            _logger.Error("Diagnóstico de disco", ex);
        }
        finally { IsMeasuringDisk = false; }
    }

    [RelayCommand]
    private void OpenSearchSettings() => SafeLinks.Open("ms-settings:cortana-windowssearch", _logger);
}
