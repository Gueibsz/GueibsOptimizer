using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

/// <summary>16.5: armazenamento reservado: ver o estado (DISM), desligar e religar, com desfazer na Restauração.</summary>
public sealed partial class WindowsViewModel
{
    public ReservedStorageService? ReservedStorage { get; set; }

    [ObservableProperty] private bool _isReservedRunning;
    [ObservableProperty] private string _reservedStatus = "Armazenamento reservado: clique em Ver estado.";

    /// <summary>Último estado lido (nulo = ainda não lido ou o DISM não informou).</summary>
    public bool? ReservedState { get; private set; }

    public string ReservedGetCommand => ReservedStorageService.Display(ReservedStorageService.GetArgs);
    public string ReservedDisableCommand => ReservedStorageService.Display(ReservedStorageService.SetArgs(false));

    [RelayCommand]
    private async Task CheckReservedStorageAsync()
    {
        if (IsReservedRunning || ReservedStorage is null) return;
        IsReservedRunning = true;
        ReservedStatus = "Lendo o estado pelo DISM...";
        try
        {
            ReservedState = await Task.Run(ReservedStorage.ReadAsync);
            ReservedStatus = ReservedStorageService.StateText(ReservedState);
        }
        finally { IsReservedRunning = false; }
    }

    [RelayCommand] private Task DisableReservedStorageAsync() => SetReservedAsync(false);
    [RelayCommand] private Task EnableReservedStorageAsync() => SetReservedAsync(true);

    private async Task SetReservedAsync(bool enable)
    {
        if (IsReservedRunning || ReservedStorage is null) return;
        string text = enable
            ? "O Windows volta a separar espaço para as atualizações (o tamanho é definido pelo Windows). Continuar?"
            : "Libera o espaço que o Windows separa para as atualizações (em geral alguns GB). As atualizações continuam funcionando, mas passam a usar o espaço livre comum; com o disco quase cheio elas podem falhar. Dá para desfazer na Restauração. Continuar?";
        if (!_dialogs.Confirm(enable ? "Religar o armazenamento reservado" : "Desligar o armazenamento reservado", text)) return;
        IsReservedRunning = true;
        try
        {
            var before = ReservedState ?? await Task.Run(ReservedStorage.ReadAsync);
            var r = await Task.Run(() => ReservedStorage.SetAsync(enable, before));
            ReservedStatus = r.Message;
            if (r.Success && !r.Simulated) ReservedState = enable;
        }
        finally { IsReservedRunning = false; }
    }
}
