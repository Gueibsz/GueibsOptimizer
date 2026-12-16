using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

/// <summary>Cartão do Modo Jogo automático na tela Jogos (2.9).</summary>
public sealed partial class GameModeViewModel : ObservableObject
{
    private readonly GameModeService _service;
    private readonly IGameModeSystem _system;
    private readonly AppSettings _settings;
    private readonly Func<IReadOnlySet<string>> _games;
    private readonly IDialogService _dialogs;
    private readonly bool _dryRun;
    private bool _loading;

    public GameModeViewModel(GameModeService service, IGameModeSystem system, AppSettings settings,
        Func<IReadOnlySet<string>> games, IDialogService dialogs, bool dryRun)
    {
        _service = service;
        _system = system;
        _settings = settings;
        _games = games;
        _dialogs = dialogs;
        _dryRun = dryRun;
        _loading = true;
        IsEnabled = service.IsRunning;
        SwitchPowerPlan = settings.GameModeSwitchPowerPlan;
        ReopenApps = settings.GameModeReopenApps;
        FreeRam = settings.GameModeFreeRam;
        LowerBackground = settings.GameModeLowerBackground;
        PurgeStandby = settings.GameModePurgeStandby;
        foreach (var a in settings.GameModeCloseApps.Select(GameModeService.Normalize).Distinct().Order()) CloseApps.Add(a);
        foreach (var a in settings.GameModeNeverLower.Select(GameModeService.Normalize).Distinct().Order()) NeverLower.Add(a);
        _loading = false;
        CloseApps.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoApps));
        NeverLower.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoNeverLower));
        service.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(UpdateStatus);
        UpdateStatus();
    }

    /// <summary>Meus Jogos terminou de procurar: os executáveis encontrados também abrem o Modo Jogo.</summary>
    public void UpdateLibrary(IEnumerable<Models.GameEntry> games) => _service.UpdateLibraryGames(games.Select(g => g.ExeName));

    /// <summary>Opções atuais (lidas pelo serviço a cada jogo que abre).</summary>
    public static GameModeOptions OptionsFrom(AppSettings s) =>
        new(s.GameModeSwitchPowerPlan, s.GameModeCloseApps, s.GameModeReopenApps, s.GameModeFreeRam,
            s.GameModeLowerBackground, s.GameModeNeverLower, s.GameModePurgeStandby);

    public ObservableCollection<string> CloseApps { get; } = [];
    public bool HasNoApps => CloseApps.Count == 0;
    public ObservableCollection<string> NeverLower { get; } = [];
    public bool HasNoNeverLower => NeverLower.Count == 0;
    public ObservableCollection<string> RunningChoices { get; } = [];

    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] private bool _switchPowerPlan;
    [ObservableProperty] private bool _reopenApps;
    [ObservableProperty] private bool _freeRam;
    [ObservableProperty] private bool _lowerBackground;
    [ObservableProperty] private bool _purgeStandby;
    [ObservableProperty] private string? _selectedChoice;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string _lastSessionText = string.Empty;
    [ObservableProperty] private bool _isActive;

    partial void OnIsEnabledChanged(bool value)
    {
        if (_loading) return;
        _settings.GameModeEnabled = value;
        _settings.Save();
        if (value) _service.Start();
        else _ = _service.StopAsync();
        UpdateStatus();
    }

    partial void OnSwitchPowerPlanChanged(bool value) => Save(() => _settings.GameModeSwitchPowerPlan = value);
    partial void OnReopenAppsChanged(bool value) => Save(() => _settings.GameModeReopenApps = value);
    partial void OnFreeRamChanged(bool value) => Save(() => _settings.GameModeFreeRam = value);
    partial void OnLowerBackgroundChanged(bool value) => Save(() => _settings.GameModeLowerBackground = value);
    partial void OnPurgeStandbyChanged(bool value) => Save(() => _settings.GameModePurgeStandby = value);

    private void Save(Action change)
    {
        if (_loading) return;
        change();
        _settings.Save();
    }

    /// <summary>Lista os programas abertos com janela que podem entrar na lista (sem os protegidos e sem os jogos).</summary>
    [RelayCommand]
    private async Task RefreshChoicesAsync()
    {
        var games = _games();
        var apps = await Task.Run(_system.ListProcesses);
        RunningChoices.Clear();
        foreach (var name in apps.Where(a => a.HasWindow).Select(a => GameModeService.Normalize(a.ExeName))
                     .Where(n => GameModeService.RejectReason(n, games) is null && !CloseApps.Contains(n))
                     .Distinct().Order())
            RunningChoices.Add(name);
        SelectedChoice = RunningChoices.FirstOrDefault();
    }

    [RelayCommand]
    private void AddApp()
    {
        if (SelectedChoice is not { } name) return;
        if (GameModeService.RejectReason(name, _games()) is { } reason)
        {
            _dialogs.Info("Modo Jogo", reason);
            return;
        }
        var n = GameModeService.Normalize(name);
        if (CloseApps.Contains(n)) return;
        CloseApps.Add(n);
        RunningChoices.Remove(name);
        SelectedChoice = RunningChoices.FirstOrDefault();
        SaveList();
    }

    [RelayCommand]
    private void RemoveApp(string name)
    {
        if (CloseApps.Remove(name)) SaveList();
    }

    /// <summary>3.0: o programa escolhido nunca tem a prioridade abaixada (ex.: chat de voz, transmissão).</summary>
    [RelayCommand]
    private void AddNeverLower()
    {
        if (SelectedChoice is not { } name) return;
        var n = GameModeService.Normalize(name);
        if (n == ".exe" || NeverLower.Contains(n)) return;
        NeverLower.Add(n);
        SaveList();
    }

    [RelayCommand]
    private void RemoveNeverLower(string name)
    {
        if (NeverLower.Remove(name)) SaveList();
    }

    private void SaveList()
    {
        _settings.GameModeCloseApps = CloseApps.ToList();
        _settings.GameModeNeverLower = NeverLower.ToList();
        _settings.Save();
    }

    private void UpdateStatus()
    {
        IsActive = _service.State == GameModeState.Active;
        StatusText = _service.State switch
        {
            GameModeState.Off => "Desligado.",
            GameModeState.Waiting => _dryRun ? "Simulação: aguardando um jogo da lista (nada será alterado)." : "Aguardando um jogo da lista.",
            _ => _dryRun ? $"Simulação: {_service.Session!.Game} aberto; nada foi alterado, veja o log." : $"Ativo: {_service.Session!.Game}"
        };
        if (_service.Session is { LoweredProcesses.Count: > 0 } active)
            StatusText += "\n" + (_dryRun
                ? $"Simulação: {active.LoweredProcesses.Count} programa(s) em segundo plano teria(m) a prioridade abaixada agora."
                : $"Prioridade abaixada agora em {active.LoweredProcesses.Count} programa(s) em segundo plano.");
        if (_service.LastSession is { } last)
            LastSessionText = LastSessionSummary(last);
    }

    /// <summary>Resumo da última sessão (uma linha por assunto; o Tr traduz linha a linha).</summary>
    public static string LastSessionSummary(GameModeSession last)
    {
        string main = last.Simulated
                ? $"Última sessão (simulação): {last.Game}. Nada foi alterado."
                : last.AppliedPlan is null
                    ? $"Última sessão: {last.Game}. Plano de energia não trocado; {last.ClosedCount} app(s) fechado(s), {last.ReopenedCount} reaberto(s)."
                    : $"Última sessão: {last.Game}. Plano de energia trocado e devolvido; {last.ClosedCount} app(s) fechado(s), {last.ReopenedCount} reaberto(s).";
        if (last.Simulated) return main;
        if (last.LoweredCount > 0)
            main += "\n" + $"Prioridade abaixada em {last.LoweredCount} programa(s) em segundo plano; {last.PriorityRestoredCount} devolvida(s) pelo app (os outros fecharam ou foram trocados por outro programa).";
        if (last.StandbyPurges > 0)
            main += "\n" + $"Memória em espera limpa {last.StandbyPurges} vez(es) porque faltou memória livre.";
        return main;
    }
}
