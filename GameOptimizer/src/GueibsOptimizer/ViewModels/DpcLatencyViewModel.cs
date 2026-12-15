using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

/// <summary>3.2: Medidor de DPC/ISR na tela de Testes. Só mede e explica; não mexe em drivers.</summary>
public sealed partial class DpcLatencyViewModel(IDpcMonitor monitor, Logger logger) : ObservableObject
{
    public const int MaxDriversShown = 10;

    private CancellationTokenSource? _cts;

    public IReadOnlyList<int> Durations { get; } = [10, 30, 60];
    public ObservableCollection<string> Lines { get; } = [];
    public ObservableCollection<DriverLatency> Drivers { get; } = [];

    [ObservableProperty] private int _duration = 30;
    [ObservableProperty] private bool _isMeasuring;
    [ObservableProperty] private string _status = "Deixe o PC como fica quando o problema aparece (jogo aberto, áudio tocando) e meça.";

    [RelayCommand]
    private async Task MeasureAsync()
    {
        if (IsMeasuring) return;
        IsMeasuring = true;
        Lines.Clear();
        Drivers.Clear();
        _cts = new CancellationTokenSource();
        int total = Duration;
        Status = $"Medindo: 0 de {total} s.";
        try
        {
            var report = await monitor.MeasureAsync(total, new Progress<int>(s => Status = $"Medindo: {s} de {total} s."), _cts.Token);
            foreach (var line in report.Lines) Lines.Add(line);
            foreach (var d in report.Drivers.Take(MaxDriversShown)) Drivers.Add(d);
            Status = $"Medição de {total} s concluída.";
            logger.Info($"DPC/ISR: {report.Verdict}; maior DPC {report.HighestDpcUs:0} µs, maior ISR {report.HighestIsrUs:0} µs; " +
                        $"pior driver {(report.Drivers.Count > 0 ? report.Drivers[0].Driver : "-")}.");
        }
        catch (OperationCanceledException)
        {
            Status = "Medição cancelada.";
        }
        catch (Win32Exception ex)
        {
            logger.Error("Falha na medição de DPC/ISR", ex);
            Status = ex.NativeErrorCode == 5
                ? "O Windows recusou o rastreamento do kernel (acesso negado). Abra o app como administrador."
                : $"Não foi possível medir: {ex.Message}";
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            IsMeasuring = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();
}
