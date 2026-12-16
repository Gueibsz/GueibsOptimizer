using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

/// <summary>Linha da lista de mudanças: texto pronto para o conversor Tr.</summary>
public sealed record NetAdapterChangeRow(string Name, string From, string To);

/// <summary>
/// 13.6: propriedades do adaptador de rede, com originais guardados, proteção de 60 s e recusa em sessão remota.
/// Ping, jitter e perda são só medidos antes e depois; nada é prometido.
/// </summary>
public sealed partial class NetworkAdapterViewModel(
    INetAdapterShell shell, NetAdapterBackupStore backup, IDialogService dialogs, Logger logger) : ObservableObject
{
    public Func<bool> IsRemoteSession { get; init; } = NetworkAdapterTuning.IsRemoteSession;
    public Func<CancellationToken, Task<PingStats?>> Ping { get; init; } = _ => Task.FromResult<PingStats?>(null);
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;
    /// <summary>Espera o adaptador voltar depois da mudança (o driver reinicia o link).</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromSeconds(8);

    private RevertGuard? _guard;
    private IReadOnlyList<NetAdapterChange> _planned = [];

    public ObservableCollection<NetAdapterInfo> Adapters { get; } = [];
    public ObservableCollection<NetAdapterChangeRow> Changes { get; } = [];
    public ObservableCollection<string> Lines { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasBackup))] private NetAdapterInfo? _selectedAdapter;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isWaitingConfirm;
    [ObservableProperty] private bool _hasChanges;

    public bool HasBackup => SelectedAdapter is { } a && backup.Get(a.Name).Count > 0;

    partial void OnSelectedAdapterChanged(NetAdapterInfo? value)
    {
        _planned = [];
        Changes.Clear();
        HasChanges = false;
    }

    [RelayCommand]
    private async Task LoadAdaptersAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        Lines.Clear();
        try
        {
            var r = await shell.ReadAsync(NetworkAdapterTuning.ListScript());
            Adapters.Clear();
            if (r.Success)
                foreach (var a in NetworkAdapterTuning.ParseAdapters(r.StdOut)) Adapters.Add(a);
            if (Adapters.Count == 0) Lines.Add("Nenhum adaptador de rede físico conectado foi encontrado.");
            SelectedAdapter = Adapters.FirstOrDefault(a => a.IsDefaultRoute) ?? Adapters.FirstOrDefault();
        }
        catch (System.Text.Json.JsonException ex) { Fail(ex); }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ReadPropertiesAsync()
    {
        if (IsBusy || SelectedAdapter is not { } a) return;
        IsBusy = true;
        Lines.Clear();
        Changes.Clear();
        try
        {
            var r = await shell.ReadAsync(NetworkAdapterTuning.ReadScript(a.Name));
            if (!r.Success) { Lines.Add("Não foi possível ler as propriedades do adaptador. Detalhes no log."); logger.Warn(r.StdErr); return; }
            var (props, turnOff) = NetworkAdapterTuning.ParseProperties(r.StdOut);
            _planned = NetworkAdapterTuning.Plan(props, turnOff);
            foreach (var c in _planned) Changes.Add(Row(c));
            HasChanges = _planned.Count > 0;
            Lines.Add(_planned.Count == 0
                ? "Nada a mudar: o driver não expõe essas propriedades ou elas já estão desligadas."
                : "O driver expõe estas propriedades. Nada foi mudado ainda.");
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or System.IO.InvalidDataException) { Fail(ex); }
        finally { IsBusy = false; }
    }

    private static NetAdapterChangeRow Row(NetAdapterChange c) =>
        new(c.DisplayName, Show(c.From), Show(c.To));

    private static string Show(string v) => v switch { "0" => "Desligado", "1" => "Ligado", "Enabled" => "Ligado", "Disabled" => "Desligado", _ => v };

    [RelayCommand]
    private async Task ApplyAsync()
    {
        if (IsBusy || SelectedAdapter is not { } a || _planned.Count == 0) return;
        if (IsRemoteSession())
        {
            Lines.Clear();
            Lines.Add("Recusado: este PC está numa sessão de Área de Trabalho Remota. Mudar o adaptador pode derrubar a conexão.");
            return;
        }
        if (!dialogs.Confirm("Adaptador de rede",
                "O adaptador vai reiniciar e a internet cai por alguns segundos. Se você não confirmar em 60 segundos, tudo volta ao original sozinho. Continuar?"))
            return;
        bool onlyInternet = a.IsDefaultRoute && Adapters.Count(x => x.IsDefaultRoute) == 1;
        if (onlyInternet && !dialogs.Confirm("Único adaptador com internet",
                "Este é o único adaptador com internet. Se você usa acesso remoto (AnyDesk, TeamViewer, Parsec...), a conexão vai cair por alguns segundos. Tem certeza?"))
            return;

        IsBusy = true;
        Lines.Clear();
        var changes = _planned;
        try
        {
            var before = await Ping(CancellationToken.None);
            backup.Remember(a.Name, changes); // originais guardados antes de qualquer mudança
            OnPropertyChanged(nameof(HasBackup));
            var r = await shell.WriteAsync($"Propriedades do adaptador {a.Name}", NetworkAdapterTuning.WriteScript(a.Name, changes, useTo: true));
            if (r.Simulated)
            {
                Lines.Add("Simulação: as propriedades seriam mudadas, e o app esperaria 60 segundos pela sua confirmação antes de voltar ao original.");
                return;
            }
            if (!r.Success)
            {
                logger.Warn(r.StdErr);
                Lines.Add("O driver recusou a mudança. Voltando ao original...");
                await RevertAsync(a.Name);
                return;
            }
            await Delay(Settle, CancellationToken.None);
            var after = await Ping(CancellationToken.None);
            AddPing("Antes", before);
            AddPing("Depois", after);
            Lines.Add("A diferença pode ser nenhuma: muitos PCs não mudam nada. Mantenha só se a medição ou o jogo mostrarem melhora.");
            Lines.Add("Clique em \"Manter\" em até 60 segundos, senão tudo volta ao original.");

            _guard = new RevertGuard(Delay);
            IsWaitingConfirm = true;
            IsBusy = false;
            bool kept = await _guard.WaitAsync();
            IsWaitingConfirm = false;
            IsBusy = true;
            if (kept) Lines.Add("Mantido. Os valores originais continuam guardados para \"Restaurar originais\".");
            else
            {
                Lines.Add("Sem confirmação: voltando ao original...");
                await RevertAsync(a.Name);
            }
        }
        catch (Exception ex) when (ex is System.IO.InvalidDataException or System.IO.IOException or UnauthorizedAccessException) { Fail(ex); }
        finally { IsBusy = false; IsWaitingConfirm = false; }
    }

    private void AddPing(string label, PingStats? p)
    {
        if (p is null) { Lines.Add(label == "Antes" ? "Antes: ping não medido." : "Depois: ping não medido."); return; }
        Lines.Add(label == "Antes"
            ? $"Antes: ping {p.AvgMs:0.0} ms · jitter {p.JitterMs:0.0} ms · perda {p.LossPercent:0}%"
            : $"Depois: ping {p.AvgMs:0.0} ms · jitter {p.JitterMs:0.0} ms · perda {p.LossPercent:0}%");
    }

    [RelayCommand]
    private void Keep() => _guard?.Confirm();

    [RelayCommand]
    private async Task RestoreOriginalsAsync()
    {
        if (IsBusy || SelectedAdapter is not { } a) return;
        IsBusy = true;
        Lines.Clear();
        try { await RevertAsync(a.Name); }
        catch (Exception ex) when (ex is System.IO.InvalidDataException or System.IO.IOException) { Fail(ex); }
        finally { IsBusy = false; }
    }

    private async Task RevertAsync(string adapter)
    {
        var saved = backup.Get(adapter);
        if (saved.Count == 0) { Lines.Add("Não há valores originais guardados para este adaptador."); return; }
        var r = await shell.WriteAsync($"Restaurar o adaptador {adapter}", NetworkAdapterTuning.WriteScript(adapter, saved, useTo: false));
        if (r.Simulated) { Lines.Add("Simulação: os valores originais seriam restaurados."); return; }
        if (r.Success)
        {
            backup.Forget(adapter);
            Lines.Add("Valores originais restaurados.");
        }
        else
        {
            logger.Warn(r.StdErr);
            Lines.Add("Não foi possível restaurar. Os originais continuam guardados; tente de novo.");
        }
        OnPropertyChanged(nameof(HasBackup));
    }

    private void Fail(Exception ex)
    {
        Lines.Add("Não foi possível concluir. Detalhes no log.");
        logger.Error("Adaptador de rede", ex);
    }
}
