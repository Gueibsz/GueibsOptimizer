using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;

namespace GueibsOptimizer.ViewModels;

/// <summary>Uma linha do detalhe por tarefa (nome, pasta, estado atual, estado original guardado, descrição).</summary>
public sealed partial class TelemetryTaskRow(TelemetryTaskState state, Func<TelemetryTaskRow, Task> reenable) : ObservableObject
{
    public TelemetryTaskDefinition Definition => state.Task;
    public string Name => state.Task.Name;
    public string Folder => state.Task.Folder;
    public string Description => state.Task.Description;

    public string CurrentText => state.Protected ? "Protegida pelo Windows"
        : state.Enabled switch { true => "Habilitada", false => "Desabilitada", _ => "Não existe neste Windows" };

    public string OriginalText => state.OriginalEnabled switch
    {
        true => "Original guardado: habilitada",
        false => "Original guardado: desabilitada",
        _ => "Original: não guardado"
    };

    public bool IsEnabled => state.Enabled == true;
    public bool CanReenable => state.Enabled == false;

    [RelayCommand]
    private Task ReenableAsync() => reenable(this);
}

/// <summary>
/// Fase 12: interruptor único "Telemetria" (política + serviços + tarefas agendadas), detalhe por tarefa e contagem
/// para o Painel. Usado na tela Defender e IA e no cartão de privacidade do Painel.
/// </summary>
public sealed partial class TelemetryToggleViewModel : ObservableObject
{
    private readonly TelemetryToggleService _service;
    private readonly IDialogService _dialogs;
    private readonly Logger _logger;

    public TelemetryToggleViewModel(TelemetryToggleService service, IDialogService dialogs, Logger logger)
    {
        _service = service;
        _dialogs = dialogs;
        _logger = logger;
        WeakReferenceMessenger.Default.Register<TelemetryToggleViewModel, TweaksChangedMessage>(this, static (vm, msg) => _ = vm.RefreshAsync());
    }

    /// <summary>Abre a tela Defender e IA (definido pelo App; usado pelo cartão do Painel).</summary>
    public Action? OpenPage { get; set; }

    [ObservableProperty] private TelemetryToggleState _state = TelemetryToggleState.NotApplicable;
    [ObservableProperty] private IReadOnlyList<TelemetryTaskRow> _tasks = [];
    [ObservableProperty] private string _tasksSummary = "Verificando...";
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isLoaded;

    public string StateText => TelemetryToggle.Text(State);
    public bool IsApplicable => State != TelemetryToggleState.NotApplicable;

    /// <summary>Interruptor: ligado = telemetria ligada (algo ainda não aplicado). Clicar dispara a ação.</summary>
    public bool TelemetryOn
    {
        get => State is TelemetryToggleState.On or TelemetryToggleState.Partial;
        set
        {
            if (value == TelemetryOn || IsBusy) return;
            _ = value ? EnableAsync() : DisableAsync();
        }
    }

    partial void OnStateChanged(TelemetryToggleState value)
    {
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(TelemetryOn));
        OnPropertyChanged(nameof(IsApplicable));
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            var reading = await System.Threading.Tasks.Task.Run(_service.Read);
            State = reading.State;
            Tasks = reading.Tasks.Select(t => new TelemetryTaskRow(t, ReenableAsync)).ToList();
            var (disabled, existing) = TelemetryToggle.CountTasks(reading.Tasks);
            TasksSummary = $"{disabled} de {existing} tarefas de telemetria desativadas";
            IsLoaded = true;
        }
        catch (Exception ex)
        {
            _logger.Error("Falha ao ler o estado da telemetria", ex);
            TasksSummary = "Não foi possível ler as tarefas agendadas.";
        }
        OnPropertyChanged(nameof(TelemetryOn));
    }

    private async Task DisableAsync()
    {
        if (!_dialogs.Confirm("Telemetria",
                "Desativar a telemetria? Isto aplica juntos a política de dados de diagnóstico, os serviços DiagTrack e dmwappushservice e as tarefas agendadas de telemetria. Um ponto de restauração é criado antes.\n\nIsso reduz coleta e atividade em segundo plano, mas não zera toda a comunicação com a Microsoft: Windows Update, Defender e a Store continuam funcionando e enviando dados próprios."))
        {
            OnPropertyChanged(nameof(TelemetryOn));
            return;
        }
        await RunAsync(async () =>
        {
            var errors = await _service.DisableAsync(rp => System.Threading.Tasks.Task.FromResult(_dialogs.Confirm("Ponto de restauração",
                $"{rp.Message}\n\nSem o ponto de restauração você ainda pode desfazer cada ajuste pela aba Restauração. Deseja continuar mesmo assim?")));
            if (errors is null) return;
            StatusMessage = _service.DryRun
                ? "Simulação: a política, os serviços e as tarefas seriam desativados. Nada foi alterado; veja o log."
                : errors.Count == 0 ? "Telemetria desativada. Atualizações do Windows podem reativar tarefas; se isso acontecer, use Reaplicar."
                : "Alguns itens não foram aplicados. Veja o log.";
            if (errors.Count > 0) _dialogs.Error("Telemetria", string.Join("\n", errors));
        });
    }

    private async Task EnableAsync()
    {
        if (!_dialogs.Confirm("Telemetria",
                "Reativar a telemetria? A política, os serviços e as tarefas voltam ao estado que tinham antes de o app mudar. Tarefas que já estavam desabilitadas continuam desabilitadas."))
        {
            OnPropertyChanged(nameof(TelemetryOn));
            return;
        }
        await RunAsync(async () =>
        {
            var errors = await _service.EnableAsync();
            StatusMessage = _service.DryRun
                ? "Simulação: a política, os serviços e as tarefas voltariam ao estado anterior. Nada foi alterado; veja o log."
                : errors.Count == 0 ? "Telemetria reativada: os ajustes voltaram ao estado de antes."
                : "Alguns itens não foram desfeitos. Veja o log.";
            if (errors.Count > 0) _dialogs.Error("Telemetria", string.Join("\n", errors));
        });
    }

    private async Task ReenableAsync(TelemetryTaskRow row)
    {
        await RunAsync(() =>
        {
            var tweak = _service.TasksTweak;
            if (tweak is null) return System.Threading.Tasks.Task.CompletedTask;
            var r = tweak.Reenable(row.Definition);
            StatusMessage = _service.DryRun ? $"Simulação: a tarefa {row.Name} seria reativada."
                : r == TaskWriteResult.Ok ? $"Tarefa {row.Name} reativada."
                : r == TaskWriteResult.AccessDenied ? $"A tarefa {row.Name} é protegida pelo Windows e ficou como estava."
                : $"Não foi possível reativar a tarefa {row.Name}.";
            return System.Threading.Tasks.Task.CompletedTask;
        });
    }

    [RelayCommand]
    private void Open() => OpenPage?.Invoke();

    private async Task RunAsync(Func<Task> action)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            await System.Threading.Tasks.Task.Run(action);
        }
        catch (Exception ex)
        {
            _logger.Error("Falha na telemetria", ex);
            _dialogs.Error("Telemetria", ex.Message);
        }
        finally
        {
            IsBusy = false;
            WeakReferenceMessenger.Default.Send(new TweaksChangedMessage());
            await RefreshAsync();
        }
    }
}
