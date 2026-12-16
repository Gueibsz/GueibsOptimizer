using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

/// <summary>13.9: repositório de componentes (WinSxS): analisar e limpar, com ponto de restauração, cancelar e espaço livre antes/depois.</summary>
public sealed partial class WindowsViewModel
{
    public ComponentStoreRunner? ComponentRunner { get; set; }
    public IRestorePointService? ComponentRestorePoints { get; set; }

    /// <summary>Espaço livre no disco do Windows (os testes trocam).</summary>
    public Func<long?> FreeSpace { get; set; } = () =>
    {
        try { return new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).AvailableFreeSpace; }
        catch (IOException) { return null; }
    };

    public ObservableCollection<string> ComponentLines { get; } = [];
    [ObservableProperty] private bool _isComponentRunning;
    private CancellationTokenSource? _componentCts;

    public string ComponentAnalyzeCommand => ComponentStore.Display(ComponentStore.AnalyzeArgs);
    public string ComponentCleanupCommand => ComponentStore.Display(ComponentStore.CleanupArgs);

    [RelayCommand]
    private async Task AnalyzeComponentStoreAsync()
    {
        if (IsComponentRunning || ComponentRunner is null) return;
        IsComponentRunning = true;
        ComponentLines.Clear();
        ComponentLines.Add("Analisando o repositório de componentes (pode levar alguns minutos)...");
        _componentCts = new CancellationTokenSource();
        try
        {
            var run = await Task.Run(() => ComponentRunner.RunAsync(ComponentStore.AnalyzeArgs, null, _componentCts.Token));
            ComponentLines.Clear();
            if (run.Simulated) { ComponentLines.Add("Simulação: a análise do DISM seria executada."); return; }
            if (Interrupted(run)) return;
            foreach (var l in ComponentStore.Describe(ComponentStore.Parse(run.Output))) ComponentLines.Add(l);
        }
        finally { IsComponentRunning = false; }
    }

    [RelayCommand]
    private async Task CleanComponentStoreAsync()
    {
        if (IsComponentRunning || ComponentRunner is null) return;
        if (!_dialogs.Confirm("Limpar o repositório de componentes",
                "Remove versões antigas de componentes substituídos por atualizações. Um ponto de restauração é criado antes. As atualizações instaladas continuam podendo ser desinstaladas (o app nunca usa /ResetBase). Pode levar de 5 a 30 minutos e não reinicia o PC. Continuar?"))
            return;
        IsComponentRunning = true;
        ComponentLines.Clear();
        _componentCts = new CancellationTokenSource();
        try
        {
            if (ComponentRestorePoints is { } rp)
            {
                ComponentLines.Add("Criando ponto de restauração...");
                var point = await Task.Run(() => rp.CreateAsync("Gueibs Optimizer - antes de limpar o repositório de componentes"));
                ComponentLines.Add(point.Message);
                if (!point.Success && !point.Simulated && !_dialogs.Confirm("Ponto de restauração", "Não foi possível criar o ponto de restauração. Continuar mesmo assim?"))
                    return;
            }
            long? before = FreeSpace();
            ComponentLines.Add("Limpando (pode levar de 5 a 30 minutos)...");
            var run = await Task.Run(() => ComponentRunner.RunAsync(ComponentStore.CleanupArgs, null, _componentCts.Token));
            if (run.Simulated) { ComponentLines.Add("Simulação: a limpeza do DISM seria executada, sem /ResetBase."); return; }
            if (Interrupted(run)) return;
            long? after = FreeSpace();
            ComponentLines.Add(run.ExitCode == 0 ? "Limpeza concluída." : $"O DISM terminou com o código {run.ExitCode}. Detalhes no log.");
            if (before is { } b && after is { } a)
            {
                double freed = Math.Max(0, a - b);
                ComponentLines.Add($"Espaço livre antes: {ComponentStore.Gb(b)} · depois: {ComponentStore.Gb(a)} · liberado: {ComponentStore.Gb(freed)}");
            }
            ComponentLines.Add("Para liberar também os downloads do Windows Update já instalados, use \"Cache do Windows Update\" na Limpeza acima.");
        }
        finally { IsComponentRunning = false; }
    }

    private bool Interrupted(ComponentStoreRunner.Run run)
    {
        if (run.Cancelled) { ComponentLines.Add("Cancelado. O DISM foi encerrado."); return true; }
        if (run.TimedOut) { ComponentLines.Add("Passou de 30 minutos: o DISM foi encerrado. Tente de novo mais tarde."); return true; }
        return false;
    }

    [RelayCommand]
    private void CancelComponentStore() => _componentCts?.Cancel();
}
