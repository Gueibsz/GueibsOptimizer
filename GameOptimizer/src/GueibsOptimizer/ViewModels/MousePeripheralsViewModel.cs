using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

/// <summary>Linha de um mouse detectado: texto pronto para o Tr e o link oficial (se o fabricante é conhecido).</summary>
public sealed record MouseRow(string Title, string Detail, string? Url, string? ButtonText)
{
    public bool HasUrl => Url is not null;
}

/// <summary>13.16: fabricante do mouse pelo VID/PID e link para o software oficial; OpenMouse com aviso antes.</summary>
public sealed partial class MousePeripheralsViewModel(IDialogService dialogs, Logger logger) : ObservableObject
{
    public Func<IReadOnlyList<string?>> Read { get; init; } = PeripheralSources.ReadPointingDevices;
    public Func<string, bool> OpenLink { get; init; } = url => SafeLinks.Open(url, logger);

    public ObservableCollection<MouseRow> Rows { get; } = [];
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private bool _isBusy;

    [RelayCommand]
    private async Task DetectAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var file = PeripheralSources.Default;
            var mice = PeripheralSources.Identify(await Task.Run(Read), file);
            Rows.Clear();
            foreach (var m in mice)
                Rows.Add(m.Vendor is { } v
                    ? new MouseRow(v.Name, $"VID {m.Vid} · PID {m.Pid}", v.Url, $"Abrir o site oficial do {v.Software}")
                    : new MouseRow("Fabricante não reconhecido", $"VID {m.Vid} · PID {m.Pid}: procure o software no site do fabricante.", null, null));
            Status = mice.Count == 0 ? "Nenhum mouse USB com identificação foi encontrado." : string.Empty;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void OpenVendor(string? url)
    {
        if (url is not null) OpenLink(url);
    }

    [RelayCommand]
    private void OpenOpenMouse()
    {
        var info = PeripheralSources.Default.OpenMouse!;
        if (!dialogs.Confirm("OpenMouse",
                "O OpenMouse é um projeto de terceiros, de código aberto (AGPL-3.0), que configura alguns mouses pelo navegador (Chrome ou Edge) usando WebHID. Ele não é do Gueibs Optimizer: o app só abre a página oficial do projeto, não instala nada e nunca grava no mouse. Mudar a configuração do mouse por ferramentas de terceiros é por sua conta. Abrir a página?"))
            return;
        OpenLink(info.Url);
    }
}
