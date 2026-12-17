using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

public enum RingKind { Percent, Temperature, Clock, Power }

public enum CardState { Loading, Ready, Unavailable }

/// <summary>15.2: um anel de leitura ao vivo. Sem sensor: "—" e a dica "sensor não disponível", nunca 0 falso.</summary>
public sealed partial class LiveRing(string label, RingKind kind) : ObservableObject
{
    public string Label { get; } = label;
    public RingKind Kind { get; } = kind;

    [ObservableProperty] private double? _value;
    [ObservableProperty] private string _text = "—";
    [ObservableProperty] private double _fraction;
    [ObservableProperty] private ThermalLevel _level = ThermalLevel.NoReference;
    [ObservableProperty] private string _hint = "sensor não disponível";
    private double _maxSeen;

    /// <summary>Limite do fabricante (Data/thermal-ranges.json) para colorir o anel de temperatura; null = sem cor de alerta.</summary>
    public double? LimitC { get; set; }
    public ThermalBands? Bands { get; set; }

    public bool HasValue => Value is not null;

    /// <summary>Nome para leitor de tela: rótulo e valor em linhas separadas (o Tr traduz linha a linha).</summary>
    public string AccessibleText => $"{Label}\n{Text}";

    partial void OnTextChanged(string value) => OnPropertyChanged(nameof(AccessibleText));

    public void Set(float? reading) => Set(reading is { } r ? r : (double?)null);

    public void Set(double? reading)
    {
        if (reading is not { } v || !double.IsFinite(v) || v < 0)
        {
            Value = null;
            Text = "—";
            Fraction = 0;
            Level = ThermalLevel.NoReference;
            Hint = "sensor não disponível";
            OnPropertyChanged(nameof(HasValue));
            return;
        }
        Value = v;
        _maxSeen = Math.Max(_maxSeen, v);
        (Text, Fraction) = Kind switch
        {
            RingKind.Percent => (MyPcFormat.Percent(v), Math.Clamp(v / 100, 0, 1)),
            RingKind.Temperature => ($"{v.ToString("0", CultureInfo.InvariantCulture)} °C", Math.Clamp(v / (LimitC ?? 100), 0, 1)),
            RingKind.Clock => (MyPcFormat.Clock(v), _maxSeen > 0 ? Math.Clamp(v / _maxSeen, 0, 1) : 0),
            _ => ($"{v.ToString("0", CultureInfo.InvariantCulture)} W", _maxSeen > 0 ? Math.Clamp(v / _maxSeen, 0, 1) : 0)
        };
        Level = Kind == RingKind.Temperature && Bands is { } b ? ThermalRanges.Classify(v, LimitC, b) : ThermalLevel.NoReference;
        Hint = Kind switch
        {
            RingKind.Clock => "lido agora; a escala vai até o maior clock lido nesta sessão",
            RingKind.Power => "lido agora; a escala vai até o maior consumo lido nesta sessão",
            RingKind.Temperature when LimitC is { } l => $"limite do fabricante: {l.ToString("0", CultureInfo.InvariantCulture)} °C",
            RingKind.Temperature => "sem limite do fabricante cadastrado para este modelo",
            _ => "lido agora"
        };
        OnPropertyChanged(nameof(HasValue));
    }
}

public sealed record MyPcLine(string Label, string Value);

/// <summary>Uma "página" de um card (uma GPU, um disco, um monitor...). O card mostra uma de cada vez (carrossel 1/N).</summary>
public sealed partial class MyPcPage(string name) : ObservableObject
{
    public string Name { get; } = name;
    public string Subtitle { get; init; } = string.Empty;
    public string? SensorKey { get; init; }
    public ObservableCollection<MyPcLine> Lines { get; } = [];
    public ObservableCollection<LiveRing> Rings { get; } = [];

    /// <summary>15.3: histórico de 60 s (buffer circular); vazio quando o card não tem gráfico.</summary>
    public SampleRing? History { get; init; }
    [ObservableProperty] private IReadOnlyList<double>? _historyValues;
    public bool HasHistory => History is not null;
    public string HistoryLabel { get; init; } = "uso nos últimos 60 s";

    [ObservableProperty] private string _notice = string.Empty;

    /// <summary>15.6: quantos pentes desenhar na ilustração da memória (0 = sem ilustração).</summary>
    public int Sticks { get; init; }
    public IReadOnlyList<int> StickList => Enumerable.Range(1, Math.Clamp(Sticks, 0, 8)).ToList();
    public bool HasSticks => Sticks > 0;

    public void PushHistory(double? value)
    {
        if (History is null || value is not { } v || !double.IsFinite(v)) return;
        History.Add(Math.Clamp(v, 0, 100));
        HistoryValues = History.ToArray();
    }

    public void SetLine(string label, string value)
    {
        for (int i = 0; i < Lines.Count; i++)
        {
            if (Lines[i].Label != label) continue;
            if (Lines[i].Value != value) Lines[i] = new MyPcLine(label, value);
            return;
        }
        Lines.Add(new MyPcLine(label, value));
    }
}

/// <summary>15.1: um card da grade. Cada card trata o seu erro (fica "indisponível" sem derrubar a página).</summary>
public sealed partial class MyPcCard(string title, string iconKey) : ObservableObject
{
    public string Title { get; } = title;
    public string IconKey { get; } = iconKey;
    public ObservableCollection<MyPcPage> Pages { get; } = [];

    [ObservableProperty] private CardState _state = CardState.Loading;
    [ObservableProperty] private string _statusText = "Carregando...";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Current), nameof(Position))] private int _index;

    public MyPcPage? Current => Pages.ElementAtOrDefault(Index);
    public string Position => Pages.Count > 1 ? $"{Index + 1}/{Pages.Count}" : string.Empty;
    public bool HasMany => Pages.Count > 1;
    public bool IsLoading => State == CardState.Loading;
    public bool IsReady => State == CardState.Ready;
    public bool IsUnavailable => State == CardState.Unavailable;

    partial void OnStateChanged(CardState value)
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(IsUnavailable));
    }

    public void SetPages(IEnumerable<MyPcPage> pages)
    {
        Pages.Clear();
        foreach (var p in pages) Pages.Add(p);
        Index = 0;
        if (Pages.Count == 0) Fail("nenhum dispositivo encontrado");
        else { State = CardState.Ready; StatusText = string.Empty; }
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(Position));
        OnPropertyChanged(nameof(HasMany));
    }

    public void Fail(string reason)
    {
        State = CardState.Unavailable;
        StatusText = $"Indisponível: {reason}";
    }

    [RelayCommand] private void Next() { if (Pages.Count > 1) Index = (Index + 1) % Pages.Count; }
    [RelayCommand] private void Previous() { if (Pages.Count > 1) Index = (Index - 1 + Pages.Count) % Pages.Count; }
}

/// <summary>Leituras ao vivo de uma placa de vídeo (um grupo do LibreHardwareMonitor).</summary>
public sealed record GpuLive(float? Load, float? Temp, float? Clock, float? Power, float? MemUsedMb, float? MemTotalMb)
{
    public static GpuLive From(IEnumerable<HardwareReading> readings)
    {
        var list = readings.ToList();
        return new GpuLive(
            Pick(list, "Load", "GPU Core", "D3D 3D"),
            Pick(list, "Temperature", "GPU Core", "GPU Hot Spot"),
            Pick(list, "Clock", "GPU Core"),
            Pick(list, "Power", "GPU Package", "GPU Power", "GPU Core"),
            Pick(list, "SmallData", "GPU Memory Used", "D3D Dedicated Memory Used"),
            Pick(list, "SmallData", "GPU Memory Total", "D3D Dedicated Memory Total"));
    }

    /// <summary>Só o sensor com o nome pedido; sem ele, null (nunca o primeiro sensor qualquer do tipo).</summary>
    private static float? Pick(List<HardwareReading> list, string type, params string[] names)
    {
        foreach (var name in names)
        {
            var hit = list.FirstOrDefault(r => r.SensorType == type && r.Sensor.Equals(name, StringComparison.OrdinalIgnoreCase) && r.Value is { } v && float.IsFinite(v));
            if (hit is not null) return hit.Value;
        }
        return null;
    }

    /// <summary>Casa o nome do WMI com o nome do LibreHardwareMonitor (um contém o outro, sem diferenciar maiúsculas).</summary>
    public static bool SameDevice(string wmiName, string sensorName)
    {
        static string N(string s) => string.Join(' ', s.Replace("(R)", "").Replace("(TM)", "").Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        string a = N(wmiName), b = N(sensorName);
        return a.Length > 0 && b.Length > 0 && (a.Contains(b) || b.Contains(a));
    }
}

/// <summary>Fase 15: a página "Meu PC" em cards ao vivo. Só lê; nada aqui altera o Windows.</summary>
public sealed partial class MyPcViewModel : ObservableObject
{
    public MyPcCard Gpu { get; } = new("Placa de vídeo", "IconGpu");
    public MyPcCard Cpu { get; } = new("Processador", "IconCpu");
    public MyPcCard Memory { get; } = new("Memória", "IconRam");
    public MyPcCard Storage { get; } = new("Armazenamento", "IconDisk");
    public MyPcCard Board { get; } = new("Placa-mãe", "IconBoard");
    public MyPcCard Monitor { get; } = new("Monitor", "IconMonitor");

    public IReadOnlyList<MyPcCard> Cards => [Gpu, Cpu, Memory, Storage, Board, Monitor];

    private ThermalFile? _thermal;
    private ThermalFile? Thermal
    {
        get
        {
            try { return _thermal ??= ThermalRanges.Default; }
            catch (System.IO.InvalidDataException) { return null; }
        }
    }

    public void ApplyThermal(LiveRing ring, string kind, string hardwareName)
    {
        if (Thermal is not { } file) return;
        ring.Bands = file.Bands;
        ring.LimitC = ThermalRanges.Find(file, kind, hardwareName)?.LimitC;
    }
}
