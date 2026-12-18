using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

/// <summary>
/// Fase 17: página "Por sua conta". Itens que as regras do app recusavam e que o dono liberou em 2026-12-18: ajustes de
/// risco Alto ("risco.*", com desfazer na Restauração), entrada automática, O&amp;O ShutUp10++ e o criador de ISO.
/// Nada daqui entra em Boost, nível, pontuação ou Otimização Completa.
/// </summary>
public sealed partial class OwnRiskViewModel(CategoryTweaksViewModel tweaks, AutoLogonService autoLogon, ShutUp10Service shutUp,
    IsoBuilder iso, IDialogService dialogs, Logger logger) : ObservableObject
{
    public CategoryTweaksViewModel Tweaks { get; } = tweaks;

    [ObservableProperty] private string _autoLogonUser = Environment.UserName;
    [ObservableProperty] private string _autoLogonStatus = string.Empty;
    [ObservableProperty] private string _shutUpStatus = string.Empty;
    [ObservableProperty] private string _isoSource = string.Empty;
    [ObservableProperty] private string _isoStatus = string.Empty;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(BuildIsoCommand), nameof(OpenShutUpCommand))] private bool _isBusy;

    public async Task RefreshAsync()
    {
        AutoLogonStatus = !autoLogon.IsEnabled() ? "Entrada automática: desligada"
            : autoLogon.CurrentUser() is { Length: > 0 } u ? $"Entrada automática: ligada ({u})"
            : "Entrada automática: ligada";
        await Tweaks.RefreshAsync();
    }

    /// <summary>O parâmetro é a caixa de senha da tela (ou o texto, nos testes). A senha não fica guardada no ViewModel.</summary>
    [RelayCommand]
    private async Task EnableAutoLogonAsync(object? parameter)
    {
        string password = parameter switch
        {
            System.Windows.Controls.PasswordBox box => box.Password,
            string s => s,
            _ => string.Empty
        };
        if (!dialogs.Confirm("Entrada automática",
                "O Windows vai entrar nesta conta sozinho ao ligar, sem pedir senha. Quem ligar o PC usa a sua conta. A senha fica no cofre do LSA do Windows, não em texto no registro. Continuar?")
            || !dialogs.Confirm("Confirmar de novo", "Confirma mesmo ligar a entrada automática? Ela pode ser desfeita aqui ou na aba Restauração."))
            return;
        try
        {
            var r = autoLogon.Enable(AutoLogonUser, Environment.MachineName, password);
            AutoLogonStatus = r.Message;
            if (parameter is System.Windows.Controls.PasswordBox box) box.Clear();
        }
        catch (InvalidOperationException ex)
        {
            AutoLogonStatus = ex.Message;
            logger.Warn($"Entrada automática: {ex.Message}");
        }
        if (!autoLogon.IsEnabled()) return;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task DisableAutoLogonAsync()
    {
        if (!autoLogon.IsEnabled())
        {
            AutoLogonStatus = "A entrada automática já está desligada.";
            return;
        }
        try
        {
            await autoLogon.UndoAsync(AutoLogonService.UndoId);
            AutoLogonStatus = autoLogon.IsEnabled() ? "Simulação: a entrada automática seria desligada." : "Entrada automática desligada.";
        }
        catch (InvalidOperationException ex)
        {
            AutoLogonStatus = ex.Message;
            logger.Warn($"Entrada automática: {ex.Message}");
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task OpenShutUpAsync()
    {
        if (!dialogs.Confirm("O&O ShutUp10++",
                "O O&O ShutUp10++ é um programa gratuito da O&O Software, não do Gueibs Optimizer. O app baixa do site oficial da O&O, confere a assinatura digital e abre. O que você mudar dentro dele fica fora do desfazer do app. Continuar?"))
            return;
        IsBusy = true;
        try
        {
            ShutUpStatus = "Baixando e conferindo o O&O ShutUp10++...";
            ShutUpStatus = (await shutUp.OpenAsync()).Message;
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or System.IO.IOException or TaskCanceledException or System.ComponentModel.Win32Exception)
        {
            ShutUpStatus = "Não foi possível baixar ou abrir o O&O ShutUp10++. Confira a internet e tente de novo.";
            logger.Warn($"O&O ShutUp10++: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public bool IsIdle() => !IsBusy;

    [RelayCommand]
    private void PickIso()
    {
        if (dialogs.PickOpenFile("ISO do Windows (*.iso)|*.iso") is { } path)
        {
            IsoSource = path;
            IsoStatus = string.Empty;
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task BuildIsoAsync()
    {
        if (IsoSource.Length == 0)
        {
            IsoStatus = "Escolha o arquivo ISO do Windows 11.";
            return;
        }
        if (dialogs.PickSaveFile("ISO (*.iso)|*.iso", "Windows11-sem-requisitos.iso") is not { } output) return;
        if (!dialogs.Confirm("Gerar ISO",
                "O ISO novo pula as verificações de TPM, Inicialização Segura e memória e deixa criar conta local. Em PC sem os requisitos, a Microsoft não garante as atualizações. Precisa de uns 8 GB livres e leva alguns minutos. Continuar?"))
            return;
        IsBusy = true;
        try
        {
            var progress = new Progress<string>(s => IsoStatus = s);
            IsoStatus = (await iso.BuildAsync(IsoSource, output, progress)).Message;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            IsoStatus = "Não foi possível copiar os arquivos do ISO. Confira o espaço livre no disco de destino.";
            logger.Warn($"ISO personalizado: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
