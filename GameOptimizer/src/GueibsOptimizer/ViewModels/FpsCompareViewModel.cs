using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

/// <summary>De onde vêm os tempos de quadro (o FpsService; nos testes, um falso).</summary>
public interface IFrameSource
{
    bool IsRunning { get; }
    string? TargetName { get; }
    event Action<double>? FrameCaptured;
}

/// <summary>
/// 3.1: Comparar FPS antes e depois. Grava uma medição do jogo em primeiro plano pela captura do PresentMon que já
/// está rodando, salva o resumo e compara duas medições do mesmo jogo (<see cref="FpsBenchmark.Compare"/>).
/// </summary>
public sealed partial class FpsCompareViewModel : ObservableObject, IDisposable
{
    /// <summary>Sem quadros por esse tempo, a gravação é descartada (jogo pausado, minimizado ou fechado).</summary>
    public static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(10);

    private readonly IFrameSource _source;
    private readonly FpsMeasurementStore _store;
    private readonly Logger _logger;
    private readonly Func<DateTime> _now;
    private readonly object _sync = new();
    private readonly List<double> _frames = [];
    private Timer? _watchdog;
    private string? _target;
    private double _recordedMs;
    private int _shownSecond = -1;
    private DateTime _lastFrame;
    private bool _recording;

    public FpsCompareViewModel(IFrameSource source, FpsMeasurementStore store, Logger logger, Func<DateTime>? now = null)
    {
        _source = source;
        _store = store;
        _logger = logger;
        _now = now ?? (() => DateTime.Now);
        foreach (var m in store.Load().OrderByDescending(m => m.TakenAt)) Measurements.Add(m);
        Measurements.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoMeasurements));
        _source.FrameCaptured += OnFrame;
    }

    public ObservableCollection<FpsMeasurement> Measurements { get; } = [];
    public bool HasNoMeasurements => Measurements.Count == 0;
    public IReadOnlyList<int> Durations { get; } = FpsBenchmark.DurationsSeconds;
    public ObservableCollection<string> ComparisonLines { get; } = [];

    [ObservableProperty] private int _duration = 60;
    [ObservableProperty] private string _label = string.Empty;
    [ObservableProperty] private bool _isRecording;
    [ObservableProperty] private string _recordStatus = "Inicie a medição de FPS acima, deixe o jogo em primeiro plano e grave.";
    [ObservableProperty] private FpsMeasurement? _before;
    [ObservableProperty] private FpsMeasurement? _after;

    partial void OnBeforeChanged(FpsMeasurement? value) => UpdateComparison();
    partial void OnAfterChanged(FpsMeasurement? value) => UpdateComparison();

    [RelayCommand]
    private void Record()
    {
        if (IsRecording) return;
        if (!_source.IsRunning)
        {
            RecordStatus = "Inicie a medição de FPS (Iniciar / parar) e deixe o jogo em primeiro plano antes de gravar.";
            return;
        }
        if (_source.TargetName is not { Length: > 0 } target)
        {
            RecordStatus = "Nenhum jogo em primeiro plano está sendo capturado ainda.";
            return;
        }
        lock (_sync)
        {
            _frames.Clear();
            _recordedMs = 0;
            _shownSecond = -1;
            _target = target;
            _lastFrame = _now();
            _recording = true;
        }
        IsRecording = true;
        RecordStatus = $"Gravando {target}: 0 de {Duration} s. Jogue normalmente, sem trocar de janela.";
        _watchdog = new Timer(_ => Ui(() => CheckStalled()), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    [RelayCommand]
    private void CancelRecording()
    {
        if (!IsRecording) return;
        Discard("Gravação cancelada.");
    }

    [RelayCommand]
    private void Remove(FpsMeasurement? m)
    {
        if (m is null || !Measurements.Remove(m)) return;
        if (Before == m) Before = null;
        if (After == m) After = null;
        Save();
    }

    /// <summary>Um quadro chegou (thread do PresentMon).</summary>
    public void OnFrame(double ms)
    {
        int second;
        bool done;
        string? target;
        lock (_sync)
        {
            if (!_recording || !FpsBenchmark.IsValidFrame(ms)) return;
            if (!string.Equals(_source.TargetName, _target, StringComparison.OrdinalIgnoreCase))
            {
                _recording = false;
                Ui(() => Discard("O jogo saiu do primeiro plano; a medição foi descartada. Grave de novo sem trocar de janela."));
                return;
            }
            _frames.Add(ms);
            _recordedMs += ms;
            _lastFrame = _now();
            done = _recordedMs >= Duration * 1000.0;
            second = (int)(_recordedMs / 1000);
            target = _target;
            if (done) _recording = false;
            else if (second == _shownSecond) return;
            _shownSecond = second;
        }
        if (done) Ui(Finish);
        else Ui(() => { if (IsRecording) RecordStatus = $"Gravando {target}: {second} de {Duration} s. Jogue normalmente, sem trocar de janela."; });
    }

    /// <summary>Uma vez por segundo durante a gravação: a captura parou, o jogo trocou ou os quadros pararam de chegar.</summary>
    public void CheckStalled()
    {
        if (!IsRecording) return;
        bool stalled;
        lock (_sync) stalled = _recording && _now() - _lastFrame > StallLimit;
        if (!_source.IsRunning) Discard("A medição de FPS foi parada; a gravação foi descartada.");
        else if (!string.Equals(_source.TargetName, _target, StringComparison.OrdinalIgnoreCase))
            Discard("O jogo saiu do primeiro plano; a medição foi descartada. Grave de novo sem trocar de janela.");
        else if (stalled) Discard("Nenhum quadro chegou por 10 s (jogo pausado, minimizado ou fechado); a medição foi descartada.");
    }

    private void Finish()
    {
        double[] frames;
        string target;
        lock (_sync)
        {
            frames = _frames.ToArray();
            target = _target ?? string.Empty;
        }
        StopWatchdog();
        IsRecording = false;
        string label = string.IsNullOrWhiteSpace(Label) ? $"#{Measurements.Count + 1}" : Label.Trim();
        var m = FpsBenchmark.Summarize(frames, target, label, _now());
        if (m is null)
        {
            RecordStatus = $"Poucos quadros capturados ({frames.Length}); a medição foi descartada. Grave por mais tempo ou confira se o jogo está em primeiro plano.";
            return;
        }
        var previous = Measurements.FirstOrDefault(x => string.Equals(x.Game, m.Game, StringComparison.OrdinalIgnoreCase));
        Measurements.Insert(0, m);
        Label = string.Empty;
        if (!Save()) return;
        string avg = m.AverageFps.ToString("0", CultureInfo.InvariantCulture);
        RecordStatus = $"Medição salva: {m.Label} — {avg} FPS médio.";
        _logger.Info($"FPS: medição {m.Label} de {m.Game} salva ({avg} FPS médio, {m.Frames} quadros, {m.Seconds} s).");
        if (previous is not null)
        {
            Before = previous;
            After = m;
        }
    }

    private void Discard(string message)
    {
        lock (_sync)
        {
            _recording = false;
            _frames.Clear();
        }
        StopWatchdog();
        IsRecording = false;
        RecordStatus = message;
    }

    private bool Save()
    {
        try
        {
            _store.Save(Measurements);
            while (Measurements.Count > FpsMeasurementStore.MaxItems) Measurements.RemoveAt(Measurements.Count - 1);
            return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _logger.Error("Não foi possível salvar a medição de FPS", ex);
            RecordStatus = $"Não foi possível salvar a medição: {ex.Message}";
            return false;
        }
    }

    private void UpdateComparison()
    {
        ComparisonLines.Clear();
        if (Before is null || After is null) return;
        foreach (var line in FpsBenchmark.Compare(Before, After).Lines) ComparisonLines.Add(line);
    }

    private void StopWatchdog()
    {
        _watchdog?.Dispose();
        _watchdog = null;
    }

    private static void Ui(Action action)
    {
        var d = System.Windows.Application.Current?.Dispatcher;
        if (d is null || d.CheckAccess()) action();
        else d.BeginInvoke(action);
    }

    public void Dispose()
    {
        _source.FrameCaptured -= OnFrame;
        StopWatchdog();
    }
}
