using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

/// <summary>Resultado do DISM /AnalyzeComponentStore (tamanhos em bytes; nulo quando a linha não veio).</summary>
public sealed record ComponentStoreReport(double? ActualBytes, double? SharedBytes, double? BackupsBytes, double? CacheBytes,
    int? ReclaimablePackages, bool? CleanupRecommended)
{
    /// <summary>Sobrecarga do repositório, pela definição da Microsoft: Backups e recursos desabilitados + Cache e dados temporários.</summary>
    public double? OverheadBytes => BackupsBytes is { } b && CacheBytes is { } c ? b + c : BackupsBytes ?? CacheBytes;
    public bool IsEmpty => ActualBytes is null && SharedBytes is null && BackupsBytes is null && CacheBytes is null && ReclaimablePackages is null && CleanupRecommended is null;
}

/// <summary>
/// 13.9: repositório de componentes (WinSxS). Só /AnalyzeComponentStore e /StartComponentCleanup; nunca /ResetBase
/// (que impede desinstalar atualizações). O parser procura palavras-chave em inglês e em português, porque a saída
/// do DISM segue o idioma da interface do Windows.
/// </summary>
public static partial class ComponentStore
{
    public static readonly IReadOnlyList<string> AnalyzeArgs = ["/Online", "/Cleanup-Image", "/AnalyzeComponentStore"];
    public static readonly IReadOnlyList<string> CleanupArgs = ["/Online", "/Cleanup-Image", "/StartComponentCleanup"];
    public const string FileName = "DISM.exe";
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(30);

    public static string Display(IReadOnlyList<string> args) => "DISM " + string.Join(" ", args);

    [GeneratedRegex(@"^\s*(?<label>[^:]+?)\s*:\s*(?<value>.+?)\s*$")]
    private static partial Regex LineRegex();

    [GeneratedRegex(@"^(?<n>\d+(?:[.,]\d+)?)\s*(?<u>bytes|KB|MB|GB|TB)$", RegexOptions.IgnoreCase)]
    private static partial Regex SizeRegex();

    public static double? ParseSize(string text)
    {
        var m = SizeRegex().Match(text.Trim());
        if (!m.Success) return null;
        if (!double.TryParse(m.Groups["n"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n) || n < 0)
            return null;
        double mult = m.Groups["u"].Value.ToUpperInvariant() switch { "KB" => 1024d, "MB" => 1024d * 1024, "GB" => 1024d * 1024 * 1024, "TB" => 1024d * 1024 * 1024 * 1024, _ => 1 };
        return Math.Min(n * mult, 1e15);
    }

    private static bool Has(string label, params string[] words) => words.All(w => label.Contains(w, StringComparison.OrdinalIgnoreCase));

    public static ComponentStoreReport Parse(string output)
    {
        double? actual = null, shared = null, backups = null, cache = null;
        int? reclaim = null;
        bool? recommended = null;
        foreach (var raw in output.Replace("\0", string.Empty).Split('\n'))
        {
            var m = LineRegex().Match(raw.TrimEnd('\r'));
            if (!m.Success) continue;
            string label = m.Groups["label"].Value, value = m.Groups["value"].Value;
            if ((Has(label, "Actual Size") || Has(label, "Tamanho real")) ) actual ??= ParseSize(value);
            else if (Has(label, "Shared with") || Has(label, "Compartilhado com")) shared ??= ParseSize(value);
            else if (Has(label, "Backups")) backups ??= ParseSize(value);
            else if (Has(label, "Cache")) cache ??= ParseSize(value);
            else if (Has(label, "Reclaimable") || Has(label, "recuperáveis") || Has(label, "recuperaveis"))
            {
                if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= 0 and < 100_000) reclaim ??= n;
            }
            else if (Has(label, "Cleanup Recommended") || (Has(label, "Limpeza") && Has(label, "recomendad")))
            {
                var v = value.Trim().ToLowerInvariant();
                recommended ??= v switch { "yes" or "sim" => true, "no" or "não" or "nao" => false, _ => null };
            }
        }
        return new ComponentStoreReport(actual, shared, backups, cache, reclaim, recommended);
    }

    public static string Gb(double bytes) => $"{bytes / (1024d * 1024 * 1024):0.00} GB";

    public static IReadOnlyList<string> Describe(ComponentStoreReport r)
    {
        if (r.IsEmpty) return ["Não foi possível ler o resultado do DISM. Detalhes no log."];
        var lines = new List<string>();
        if (r.ActualBytes is { } a) lines.Add($"Tamanho real do repositório: {Gb(a)}");
        if (r.SharedBytes is { } s) lines.Add($"Compartilhado com o Windows (não sai com a limpeza): {Gb(s)}");
        if (r.OverheadBytes is { } o) lines.Add($"Backups, recursos desabilitados e cache (o que a limpeza pode reduzir): {Gb(o)}");
        if (r.ReclaimablePackages is { } p) lines.Add($"Pacotes que a limpeza pode remover: {p}");
        lines.Add(r.CleanupRecommended switch
        {
            true => "O DISM recomenda a limpeza.",
            false => "O DISM não recomenda a limpeza agora.",
            _ => "O DISM não disse se recomenda a limpeza."
        });
        return lines;
    }
}

/// <summary>Executa o DISM do repositório de componentes: stdin fechado, tempo máximo de 30 min, cancelável. Em --dry-run nada roda.</summary>
public sealed class ComponentStoreRunner(Logger logger, bool dryRun, ToolLauncher? launcher = null)
{
    private readonly ToolLauncher _launch = launcher ?? IntegrityToolRunner.LaunchAsync;
    public bool DryRun => dryRun;

    public sealed record Run(bool Simulated, bool TimedOut, bool Cancelled, int ExitCode, string Output);

    public async Task<Run> RunAsync(IReadOnlyList<string> args, IProgress<string>? lines, CancellationToken ct, TimeSpan? timeout = null)
    {
        if (args.Any(a => a.Contains("ResetBase", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("/ResetBase nunca é usado.");
        string display = ComponentStore.Display(args);
        if (dryRun)
        {
            logger.Simulated($"Executar: {display}");
            lines?.Report($"[simulação] {display}");
            return new Run(true, false, false, 0, string.Empty);
        }
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? ComponentStore.Timeout);
        var output = new StringBuilder();
        logger.Info($"Executando: {display}");
        try
        {
            int code = await _launch(ComponentStore.FileName, args, Encoding.UTF8, output, lines, cts.Token).ConfigureAwait(false);
            return new Run(false, false, false, code, output.ToString());
        }
        catch (OperationCanceledException)
        {
            bool timedOut = !ct.IsCancellationRequested;
            logger.Warn(timedOut ? $"{display}: passou de 30 minutos e foi encerrado." : $"Cancelado pelo usuário: {display}");
            return new Run(false, timedOut, !timedOut, -1, output.ToString());
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            logger.Warn($"{display}: o Windows não permitiu iniciar o DISM ({ex.NativeErrorCode}).");
            return new Run(false, false, false, -1, output.ToString());
        }
    }
}
