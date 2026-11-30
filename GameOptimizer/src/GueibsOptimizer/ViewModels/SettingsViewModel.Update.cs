using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

/// <summary>Configurações > Atualização: procura a versão mais recente no GitHub e, se houver, baixa e instala sozinho.</summary>
public sealed partial class SettingsViewModel
{
    /// <summary>Serviço de atualização (null nos testes que não usam esta parte).</summary>
    public UpdateService? Updates { get; init; }

    public IDialogService? Dialogs { get; init; }

    /// <summary>Fecha o app para o instalador poder trocar o executável (o App solta o mutex de instância única antes).</summary>
    public Action? ExitForUpdate { get; init; }

    /// <summary>Chamado logo antes de iniciar o instalador: solta o mutex de instância única para o instalador não achar o app aberto.</summary>
    public Action? BeforeInstallerStarts { get; init; }

    /// <summary>Se o instalador não abriu: o App pega o mutex de novo.</summary>
    public Action? InstallerFailed { get; init; }

    public bool DryRun { get; init; }

    public string InstalledVersionText => $"Versão instalada: {UpdateService.Display(Updates?.Current ?? UpdateService.CurrentVersion())}";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckForUpdatesCommand))]
    private bool _isUpdating;

    [ObservableProperty] private string _updateStatus = string.Empty;
    [ObservableProperty] private double _updateProgress;
    [ObservableProperty] private bool _showUpdateProgress;

    private bool CanCheckForUpdates() => !IsUpdating && Updates is not null;

    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private async Task CheckForUpdatesAsync()
    {
        if (Updates is null) return;
        IsUpdating = true;
        try
        {
            UpdateStatus = "Procurando a versão mais recente no GitHub...";
            var check = await Updates.CheckAsync();
            UpdateStatus = check.Message;
            if (check.Outcome != UpdateCheckOutcome.UpdateAvailable || check.Release is not { } release) return;

            string version = UpdateService.Display(release.Version);
            if (Dialogs is not null && !Dialogs.Confirm("Atualizar o Gueibs Optimizer",
                    $"Baixar e instalar a versão {version}?\n\nO app fecha, o instalador roda sem perguntas e o app abre de novo sozinho no fim. Seus ajustes, perfis e configurações continuam."))
            {
                UpdateStatus = $"Versão {version} disponível. Atualização cancelada.";
                return;
            }

            if (DryRun)
            {
                Updates.StartInstaller(await Updates.DownloadAsync(release, null));
                UpdateStatus = $"Simulação: baixaria a versão {version}, conferiria o SHA-256 e rodaria o instalador. Nada foi baixado.";
                return;
            }

            UpdateStatus = $"Baixando a versão {version}...";
            UpdateProgress = 0;
            ShowUpdateProgress = true;
            string? setup;
            try { setup = await Updates.DownloadAsync(release, new Progress<double>(p => UpdateProgress = p)); }
            catch (InvalidOperationException ex) { UpdateStatus = ex.Message; return; }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.IO.IOException)
            {
                UpdateStatus = "O download da atualização falhou. Confira a internet e tente de novo.";
                return;
            }
            finally { ShowUpdateProgress = false; }

            UpdateStatus = $"Instalando a versão {version}: o app vai fechar e abrir de novo sozinho.";
            BeforeInstallerStarts?.Invoke();
            bool started;
            try { started = Updates.StartInstaller(setup); }
            catch (System.ComponentModel.Win32Exception) { started = false; }
            if (!started)
            {
                InstallerFailed?.Invoke();
                UpdateStatus = "O instalador não abriu. Baixe a versão nova pela página de releases do GitHub.";
                return;
            }
            ExitForUpdate?.Invoke();
        }
        finally { IsUpdating = false; }
    }
}
