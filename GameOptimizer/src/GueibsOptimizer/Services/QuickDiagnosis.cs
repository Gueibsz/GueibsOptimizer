using System.Text.Json;
using System.Text.Json.Serialization;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

public sealed record QuickDisk(string Name, string? Health, double? WearPercent, double? ReadErrorsUncorrected, double? TemperatureC);

/// <summary>Leituras do diagnóstico rápido (todas opcionais: o que não foi lido vira "não foi possível ler").</summary>
public sealed record QuickReadings(double? CpuPerformanceLimitPercent, int? WheaCorrected, int? WheaFatal, IReadOnlyList<QuickDisk> Disks, bool DisksRead);

/// <summary>
/// 13.15: diagnóstico rápido, SOMENTE LEITURA. CPU (contador "% Performance Limit": abaixo de 100 o processador está
/// sendo limitado por temperatura ou energia), erros de hardware registrados pelo WHEA-Logger nos últimos 30 dias e
/// saúde dos discos (HealthStatus e contadores de confiabilidade). Cada item sai como OK, Atenção ou Erro.
/// </summary>
public static class QuickDiagnosis
{
    public const int WheaDays = 30;

    public static IReadOnlyList<CheckItem> Evaluate(QuickReadings r) => [Cpu(r.CpuPerformanceLimitPercent), Whea(r.WheaCorrected, r.WheaFatal), .. Storage(r)];

    public static CheckItem Cpu(double? limit)
    {
        const string title = "Processador";
        if (limit is not { } l || !double.IsFinite(l))
            return new(title, CheckStatus.Attention, "Não foi possível ler o limite de desempenho do processador.", "Nada a fazer agora.");
        l = Math.Clamp(l, 0, 100);
        if (l >= 90)
            return new(title, CheckStatus.Ok, $"Rodando sem limite de temperatura ou energia ({l:0}% do desempenho permitido, medido agora).", "Nada a fazer.");
        return new(title, CheckStatus.Attention, $"O processador está limitado a {l:0}% do desempenho (por temperatura, energia ou plano de energia), medido agora.",
            "Confira as temperaturas em Hardware > Monitor com o PC sob carga, a limpeza das ventoinhas e o plano de energia.");
    }

    public static CheckItem Whea(int? corrected, int? fatal)
    {
        const string title = "Erros de hardware (WHEA)";
        if (corrected is null || fatal is null)
            return new(title, CheckStatus.Attention, "Não foi possível ler o log do sistema.", "Nada a fazer agora.");
        int c = Math.Max(0, corrected.Value), f = Math.Max(0, fatal.Value);
        if (f > 0)
            return new(title, CheckStatus.Error, $"{f} erro(s) graves de hardware nos últimos 30 dias (WHEA-Logger).",
                "Erros graves costumam vir de memória ou processador instáveis (XMP/EXPO ou overclock) ou de defeito. Teste sem overclock e rode o Diagnóstico de Memória do Windows (mdsched).");
        if (c > 0)
            return new(title, CheckStatus.Attention, $"{c} erro(s) corrigidos de hardware nos últimos 30 dias (WHEA-Logger). O Windows corrigiu, mas não deveria acontecer.",
                "Se aparecerem com frequência, teste sem overclock ou sem XMP/EXPO e rode o Diagnóstico de Memória do Windows (mdsched).");
        return new(title, CheckStatus.Ok, "Nenhum erro de hardware registrado nos últimos 30 dias.", "Nada a fazer.");
    }

    public static IEnumerable<CheckItem> Storage(QuickReadings r)
    {
        if (!r.DisksRead || r.Disks.Count == 0)
        {
            yield return new("Armazenamento", CheckStatus.Attention, "Não foi possível ler a saúde dos discos.", "Nada a fazer agora.");
            yield break;
        }
        foreach (var d in r.Disks)
        {
            string title = d.Name;
            double? wear = d.WearPercent is { } w && double.IsFinite(w) ? Math.Clamp(w, 0, 100) : null;
            double? errors = d.ReadErrorsUncorrected is { } e && double.IsFinite(e) && e >= 0 ? e : null;
            string wearText = wear is { } ww ? $"\nDesgaste informado pelo disco: {ww:0}%." : string.Empty;
            if (string.Equals(d.Health, "Unhealthy", StringComparison.OrdinalIgnoreCase))
                yield return new(title, CheckStatus.Error, "O Windows marca este disco como com defeito." + wearText,
                    "Faça cópia dos seus arquivos agora e planeje trocar o disco.");
            else if (string.Equals(d.Health, "Warning", StringComparison.OrdinalIgnoreCase) || wear >= 90 || errors > 0)
                yield return new(title, CheckStatus.Attention,
                    (errors > 0 ? $"O disco registrou {errors:0} erro(s) de leitura não corrigidos." : "O Windows avisa sobre a saúde deste disco.") + wearText,
                    "Mantenha cópia dos arquivos importantes e acompanhe; se piorar, troque o disco.");
            else if (string.Equals(d.Health, "Healthy", StringComparison.OrdinalIgnoreCase))
                yield return new(title, CheckStatus.Ok, "Saudável segundo o Windows." + wearText, "Nada a fazer.");
            else
                yield return new(title, CheckStatus.Attention, "O Windows não informou a saúde deste disco.", "Nada a fazer agora.");
        }
    }

    /// <summary>O que o Painel mostra em "O que seu PC precisa": só o que não está OK, os erros primeiro.</summary>
    public static IReadOnlyList<CheckItem> Needs(IReadOnlyList<CheckItem> items) =>
        items.Where(i => i.Status != CheckStatus.Ok).OrderByDescending(i => i.Status).ToList();

    // ---------- leitura real ----------

    public static string Script => $$"""
        $ProgressPreference = 'SilentlyContinue'
        $lim = $null
        try {
          $v = @()
          for ($i = 0; $i -lt 3; $i++) {
            $p = Get-CimInstance -ClassName Win32_PerfFormattedData_Counters_ProcessorInformation -Filter "Name='_Total'" -ErrorAction Stop
            if ($p) { $v += [double]$p.PercentPerformanceLimit }
            Start-Sleep -Milliseconds 700
          }
          if ($v.Count -gt 0) { $lim = ($v | Measure-Object -Average).Average }
        } catch {}
        $corr = $null; $fatal = $null
        try {
          $ev = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-WHEA-Logger'; StartTime = (Get-Date).AddDays(-{{WheaDays}}) } -ErrorAction Stop)
          $fatal = @($ev | Where-Object { $_.Level -le 2 }).Count
          $corr = $ev.Count - $fatal
        } catch [System.Exception] {
          if ($_.FullyQualifiedErrorId -like 'NoMatchingEventsFound*') { $corr = 0; $fatal = 0 }
        }
        $disks = $null
        try {
          $disks = @(Get-PhysicalDisk -ErrorAction Stop | ForEach-Object {
            $r = $_ | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue
            [pscustomobject]@{ name = [string]$_.FriendlyName; health = [string]$_.HealthStatus; wear = $r.Wear; readErrors = $r.ReadErrorsUncorrected; temperature = $r.Temperature }
          })
        } catch {}
        [pscustomobject]@{ cpuLimit = $lim; wheaCorrected = $corr; wheaFatal = $fatal; disksRead = ($null -ne $disks); disks = @($disks) } | ConvertTo-Json -Depth 4 -Compress
        """;

    private sealed record RawDisk(string? Name, string? Health, double? Wear, double? ReadErrors, double? Temperature);
    private sealed record Raw(double? CpuLimit, int? WheaCorrected, int? WheaFatal, bool DisksRead, List<RawDisk>? Disks);

    public static QuickReadings Parse(string json)
    {
        var r = JsonSerializer.Deserialize<Raw>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowReadingFromString })
                ?? throw new JsonException("vazio");
        var disks = (r.Disks ?? []).Where(d => d is not null && !string.IsNullOrWhiteSpace(d.Name))
            .Select(d => new QuickDisk(d.Name!.Trim(), d.Health, d.Wear, d.ReadErrors, d.Temperature)).ToList();
        return new QuickReadings(r.CpuLimit, r.WheaCorrected, r.WheaFatal, disks, r.DisksRead);
    }

    public static async Task<IReadOnlyList<CheckItem>> RunAsync(Shell shell, Logger logger)
    {
        try
        {
            var res = await shell.RunPowerShellAsync(Script, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
            if (res.Success && res.StdOut.Trim().Length > 0) return Evaluate(Parse(res.StdOut.Trim()));
            logger.Warn($"Diagnóstico rápido: {res.StdErr}");
        }
        catch (JsonException ex) { logger.Warn($"Diagnóstico rápido: {ex.Message}"); }
        return Evaluate(new QuickReadings(null, null, null, [], false));
    }
}
