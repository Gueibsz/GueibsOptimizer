using System.Diagnostics;
using System.IO;

namespace GueibsOptimizer.Services;

/// <summary>Leitura de um processo do app da NVIDIA (tempo de CPU acumulado e memória privada).</summary>
public sealed record NvProcessSample(int Pid, string Name, TimeSpan Cpu, long PrivateBytes);

public sealed record NvProcessUsage(string Name, double CpuPercent, double MemoryMb);

/// <summary>Uma configuração global do Painel de Controle NVIDIA, explicada (guia em texto; o app não aplica).</summary>
public sealed record NvidiaGuideItem(string Setting, string WhatItDoes, string WhenItHelps, string Risk);

/// <summary>
/// 13.5: app da NVIDIA, SOMENTE LEITURA. Os nomes dos processos não são publicados pela NVIDIA, então o app
/// reconhece os processos pela pasta onde o executável fica (NVIDIA Corporation\NVIDIA app). Mede CPU e memória;
/// o uso de GPU por processo não é medido. Não mata processos, não desinstala nada e não mexe no driver.
/// </summary>
public static class NvidiaApp
{
    public const string FolderMarker = @"\NVIDIA Corporation\NVIDIA app\";

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVIDIA app");

    public static bool IsAppPath(string? path) =>
        path is not null && path.Contains(FolderMarker, StringComparison.OrdinalIgnoreCase);

    /// <summary>Processo que parece ser do G-Assist (nome ou pasta com "G-Assist" ou "GAssist").</summary>
    public static bool LooksLikeGAssist(string name, string? path) =>
        name.Contains("G-Assist", StringComparison.OrdinalIgnoreCase) || name.Contains("GAssist", StringComparison.OrdinalIgnoreCase) ||
        (path?.Contains("G-Assist", StringComparison.OrdinalIgnoreCase) ?? false) || (path?.Contains("GAssist", StringComparison.OrdinalIgnoreCase) ?? false);

    /// <summary>CPU em % do PC inteiro entre duas leituras do mesmo processo; processos que fecharam no meio saem.</summary>
    public static IReadOnlyList<NvProcessUsage> Usage(IReadOnlyList<NvProcessSample> before, IReadOnlyList<NvProcessSample> after,
        TimeSpan elapsed, int processors)
    {
        if (elapsed <= TimeSpan.Zero || processors <= 0) return [];
        var prev = before.ToDictionary(b => b.Pid);
        var list = new List<NvProcessUsage>();
        foreach (var a in after)
        {
            if (!prev.TryGetValue(a.Pid, out var b) || b.Name != a.Name) continue;
            double cpu = (a.Cpu - b.Cpu).TotalMilliseconds / (elapsed.TotalMilliseconds * processors) * 100;
            list.Add(new NvProcessUsage(a.Name, Math.Clamp(double.IsFinite(cpu) ? cpu : 0, 0, 100), Math.Max(0, a.PrivateBytes) / 1048576.0));
        }
        return list.OrderByDescending(u => u.MemoryMb).ToList();
    }

    /// <summary>Lê os processos do app da NVIDIA (pelo caminho do executável).</summary>
    public static IReadOnlyList<(NvProcessSample Sample, string? Path)> Read()
    {
        var list = new List<(NvProcessSample, string?)>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    var path = p.MainModule?.FileName;
                    if (!IsAppPath(path)) continue;
                    list.Add((new NvProcessSample(p.Id, p.ProcessName, p.TotalProcessorTime, p.PrivateMemorySize64), path));
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
        }
        return list;
    }

    /// <summary>Guia baseado na ajuda oficial do Painel de Controle NVIDIA ("Manage 3D Settings") e no guia de latência da NVIDIA.</summary>
    public static IReadOnlyList<NvidiaGuideItem> Guide { get; } =
    [
        new("Modo de baixa latência",
            "Off deixa o jogo enfileirar quadros; On limita a fila a um quadro; Ultra reduz a fila ao mínimo.",
            "Em jogos sem NVIDIA Reflex, quando a GPU está no limite. Se o jogo tem Reflex, use o Reflex: ele tem prioridade.",
            "Pode baixar um pouco o FPS médio em alguns jogos."),
        new("Modo de gerenciamento de energia",
            "Controlado pelo driver, Adaptável ou Preferir desempenho máximo (mantém o clock alto nos jogos).",
            "Quando o clock da GPU cai e oscila no meio do jogo.",
            "Mais consumo e calor, também fora dos jogos, se aplicado globalmente."),
        new("Sincronização vertical",
            "Sincroniza os quadros com o monitor e elimina o tearing; Adaptável só liga quando o FPS passa da taxa do monitor.",
            "Sem G-SYNC, quando o tearing incomoda mais do que um pouco de latência.",
            "Sem G-SYNC, aumenta a latência quando o FPS bate no limite."),
        new("Taxa de quadros máxima",
            "Limita o FPS (20 a 1000) no driver.",
            "Para ficar alguns quadros abaixo da taxa do monitor com G-SYNC, ou para reduzir calor e ruído.",
            "Limite baixo demais reduz a fluidez."),
        new("Filtragem de textura - Qualidade",
            "Alto desempenho, Desempenho, Qualidade (padrão das GeForce) ou Alta qualidade.",
            "Raramente faz diferença perceptível em GPUs atuais.",
            "Alto desempenho pode piorar a nitidez das texturas."),
        new("G-SYNC",
            "Faz o monitor compatível acompanhar o FPS da GPU, sem tearing e com menos engasgos.",
            "Sempre que o monitor for compatível.",
            "Exige monitor compatível; em alguns monitores pode causar cintilação em telas de carregamento."),
        new("Substituição do DLSS (app da NVIDIA)",
            "Em Gráficos > Configurações de programa, por jogo compatível: escolhe a predefinição do DLSS ou a escala de resolução.",
            "Para usar um modelo de DLSS mais novo num jogo antigo, ou ajustar o equilíbrio entre nitidez e FPS.",
            "Predefinições diferentes podem trazer artefatos visuais em alguns jogos.")
    ];
}
