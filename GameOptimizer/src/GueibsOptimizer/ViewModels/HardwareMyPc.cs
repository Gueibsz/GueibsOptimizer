using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

public sealed record PcFieldRow(string Label, string Value);

public sealed partial class PcSectionViewModel(PcSection section) : ObservableObject
{
    public PcSection Section { get; } = section;
    public string Title => Section.Title;

    [ObservableProperty] private IReadOnlyList<PcFieldRow> _rows = [];

    public void Refresh(bool includeSerials) =>
        Rows = Section.Fields.Select(f => new PcFieldRow(f.Label, f.IsSerial && !includeSerials ? PcDetailsLogic.HiddenSerial : f.Value)).ToList();
}

/// <summary>Fase 8.6: abas do Meu PC, diagrama esquemático e exportação (.txt/.html/.json, seriais fora por padrão).</summary>
public sealed partial class HardwareViewModel
{
    private PcDetails? _details;

    public ObservableCollection<PcSectionViewModel> PcSections { get; } = [];

    // Abas do Meu PC: propriedades (nulas até carregar) em vez de PcSections[i], que gerava erro de binding com a lista vazia (BUG-030).
    public PcSectionViewModel? PcTab0 => PcSections.ElementAtOrDefault(0);
    public PcSectionViewModel? PcTab1 => PcSections.ElementAtOrDefault(1);
    public PcSectionViewModel? PcTab2 => PcSections.ElementAtOrDefault(2);
    public PcSectionViewModel? PcTab3 => PcSections.ElementAtOrDefault(3);
    public PcSectionViewModel? PcTab4 => PcSections.ElementAtOrDefault(4);
    public PcSectionViewModel? PcTab5 => PcSections.ElementAtOrDefault(5);
    public PcSectionViewModel? PcTab6 => PcSections.ElementAtOrDefault(6);

    private void RaisePcTabs()
    {
        for (int i = 0; i < 7; i++) OnPropertyChanged($"PcTab{i}");
    }
    public ObservableCollection<SlotDetail> DiagramSlots { get; } = [];
    public ObservableCollection<string> DiagramGpus { get; } = [];
    public ObservableCollection<string> DiagramDisks { get; } = [];

    [ObservableProperty] private bool _includeSerials;
    [ObservableProperty] private string _diagramCpu = "—";
    [ObservableProperty] private string _diagramChipset = "—";
    [ObservableProperty] private string _diagramMemory = "—";
    [ObservableProperty] private string _exportStatus = string.Empty;

    partial void OnIncludeSerialsChanged(bool value)
    {
        foreach (var s in PcSections) s.Refresh(value);
    }

    /// <summary>Fase 15: os cards ao vivo do Meu PC.</summary>
    public MyPcViewModel MyPc { get; } = new();
    private CancellationTokenSource? _myPcCts;

    /// <summary>Lê os dados extras do Meu PC em segundo plano (cancelável) e monta os cards; cada card trata o seu erro.</summary>
    private async Task LoadMyPcAsync()
    {
        _myPcCts?.Cancel();
        var cts = _myPcCts = new CancellationTokenSource();
        if (_summary is null)
        {
            MyPc.FailAll("não foi possível ler o hardware");
            return;
        }
        try
        {
            var extras = await MyPcReader.ReadAsync(_summary.Monitors, cts.Token);
            if (cts.IsCancellationRequested) return;
            _extras = extras;
            MyPc.Load(_summary, _details, extras);
            if (_details is not null) FillPcSections(MyPcReport.Augment(PcDetailsLogic.Sections(_details), extras));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.Error("Falha ao ler os dados do Meu PC", ex);
            MyPc.Load(_summary, _details, MyPcExtras.Empty);
        }
    }

    private void CancelMyPc() => _myPcCts?.Cancel();

    private MyPcExtras? _extras;

    private void FillPcSections(IReadOnlyList<PcSection> sections)
    {
        PcSections.Clear();
        foreach (var section in sections)
        {
            var vm = new PcSectionViewModel(section);
            vm.Refresh(IncludeSerials);
            PcSections.Add(vm);
        }
        RaisePcTabs();
    }

    /// <summary>15.10: copia "rótulo: valor" de uma linha, no idioma da tela.</summary>
    [RelayCommand]
    private void CopyPcRow(PcFieldRow? row)
    {
        if (row is null) return;
        _dialogs.CopyText($"{Core.LocalizationService.Tr(row.Label)}: {Core.LocalizationService.Tr(row.Value)}");
    }

    /// <summary>15.10: copia a aba inteira (identificadores seguem a caixa "Incluir identificadores").</summary>
    [RelayCommand]
    private void CopyPcSection(PcSectionViewModel? section)
    {
        if (section is null) return;
        _dialogs.CopyText(PcSectionText(section));
    }

    public static string PcSectionText(PcSectionViewModel section) =>
        Core.LocalizationService.Tr(section.Title) + Environment.NewLine +
        string.Join(Environment.NewLine, section.Rows.Select(r => $"{Core.LocalizationService.Tr(r.Label)}: {Core.LocalizationService.Tr(r.Value)}"));

    private async Task LoadDetailsAsync()
    {
        try
        {
            _details = await _info.CollectDetailsAsync(_summary);
            var d = _details;
            FillPcSections(PcDetailsLogic.Sections(d));
            DiagramCpu = d.Summary.Cpu is { } c ? $"{c.Name}\n{c.Cores} núcleos / {c.Threads} threads" : "CPU não identificada";
            DiagramChipset = d.Chipset;
            DiagramMemory = d.Summary.Memory.Count > 0
                ? $"{SystemSummary.Gb(d.Summary.TotalMemoryBytes)} · {d.Slots.Occupied} de {d.Slots.Total} slots"
                : "Memória não identificada";
            DiagramSlots.Clear();
            foreach (var s in d.Slots.Slots) DiagramSlots.Add(s);
            DiagramGpus.Clear();
            foreach (var g in d.Summary.Gpus) DiagramGpus.Add(g.VramBytes is { } v ? $"{g.DisplayName}\n{SystemSummary.Gb(v)} VRAM" : g.DisplayName);
            if (DiagramGpus.Count == 0) DiagramGpus.Add("GPU não identificada");
            DiagramDisks.Clear();
            foreach (var disk in d.Disks) DiagramDisks.Add($"{disk.Model}\n{GueibsOptimizer.Core.LocalizationService.Tr(disk.Kind)} · {SystemSummary.Gb(disk.SizeBytes)} · {GueibsOptimizer.Core.LocalizationService.Tr(disk.Health)}");
            if (DiagramDisks.Count == 0) DiagramDisks.Add("Disco não identificado");
            await LoadMyPcAsync();
        }
        catch (Exception ex)
        {
            _logger.Error("Falha ao coletar os detalhes do PC", ex);
            await LoadMyPcAsync(); // sem os detalhes, os cards que não dependem deles ainda aparecem
        }
    }

    /// <summary>
    /// 15.11: um botão só; o formato sai da extensão escolhida no "Salvar como" (.txt, .html ou .json). Identificadores
    /// (números de série) ficam de fora por padrão; nome do usuário, do computador, MAC e IP nunca entram. Nada vai para a rede.
    /// </summary>
    [RelayCommand]
    private void ExportReport()
    {
        if (_details is null) { _dialogs.Info("Exportar relatório", "Aguarde a leitura das informações do PC."); return; }
        var path = _dialogs.PickSaveFile(MyPcReport.SaveFilter, $"Relatorio-PC-{DateTime.Now:yyyyMMdd}.txt");
        if (path is null) return;
        string format = MyPcReport.FormatOf(path);
        var sections = _extras is { } x ? MyPcReport.Augment(PcDetailsLogic.Sections(_details), x) : PcDetailsLogic.Sections(_details);
        string content = MyPcReport.Render(sections, format, IncludeSerials, DateTime.Now);
        try
        {
            File.WriteAllText(path, content, new System.Text.UTF8Encoding(true));
            ExportStatus = $"Relatório salvo em {path}";
            _logger.Info($"Relatório do PC exportado ({format}, identificadores {(IncludeSerials ? "incluídos" : "omitidos")}).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.Error("Exportar relatório", $"Não foi possível salvar o arquivo: {ex.Message}");
        }
    }

    [RelayCommand] private void OpenCheckupTab() => SelectedTab = 2;
}
