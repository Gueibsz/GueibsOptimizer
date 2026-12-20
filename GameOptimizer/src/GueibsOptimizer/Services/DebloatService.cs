using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using GueibsOptimizer.Core;
using GueibsOptimizer.Models;

namespace GueibsOptimizer.Services;

/// <summary>Leitura do catálogo e regras puras (testadas): classificação, presets e plano de remoção.</summary>
public static class DebloatRules
{
    public static IReadOnlyList<DebloatCatalogEntry> ParseCatalog(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("apps", out var apps) || apps.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Catálogo de debloat sem a lista \"apps\".");
        var list = new List<DebloatCatalogEntry>();
        foreach (var e in apps.EnumerateArray())
        {
            string S(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : string.Empty;
            var id = S("id");
            if (id.Length == 0 || !Enum.TryParse<DebloatCategory>(S("category"), out var cat) || cat == DebloatCategory.Unclassified) continue;
            list.Add(new DebloatCatalogEntry(id, S("name").Length > 0 ? S("name") : id, cat, S("reason"), cat == DebloatCategory.Protected ? string.Empty : S("storeId")));
        }
        return list;
    }

    /// <summary>Casamento pelo nome do pacote. "*" casa qualquer trecho. Protegido vence se mais de uma regra casar.</summary>
    public static DebloatCatalogEntry? Match(IReadOnlyList<DebloatCatalogEntry> catalog, string packageName)
    {
        var hits = catalog.Where(c => Matches(c.Id, packageName)).ToList();
        return hits.FirstOrDefault(h => h.Category == DebloatCategory.Protected)
               ?? hits.FirstOrDefault(h => !h.Id.Contains('*'))
               ?? hits.FirstOrDefault();
    }

    public static bool Matches(string pattern, string name) =>
        Regex.IsMatch(name, "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase);

    /// <summary>Saída JSON do script de listagem: { packages: [...] , provisioned: [...] , provisionedError: "..." }.</summary>
    public static (IReadOnlyList<InstalledPackage> Packages, IReadOnlyDictionary<string, string> Provisioned, string? ProvisionedError) ParseInventory(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var packages = new List<InstalledPackage>();
        foreach (var p in AsArray(root, "packages"))
        {
            string S(string n) => p.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : string.Empty;
            bool B(string n) => p.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
            long? size = p.TryGetProperty("Size", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt64() : null;
            if (S("Name").Length == 0) continue;
            packages.Add(new InstalledPackage(S("Name"), S("PackageFullName"), S("Publisher"), B("NonRemovable"), B("IsFramework"), size));
        }

        var provisioned = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in AsArray(root, "provisioned"))
        {
            var display = p.TryGetProperty("DisplayName", out var d) ? d.GetString() : null;
            var pkg = p.TryGetProperty("PackageName", out var n) ? n.GetString() : null;
            if (!string.IsNullOrEmpty(display) && !string.IsNullOrEmpty(pkg)) provisioned[display] = pkg;
        }
        string? error = root.TryGetProperty("provisionedError", out var err) && err.ValueKind == JsonValueKind.String ? err.GetString() : null;
        return (packages, provisioned, string.IsNullOrWhiteSpace(error) ? null : error);
    }

    // ConvertTo-Json devolve objeto (não array) quando há um item só.
    private static IEnumerable<JsonElement> AsArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var v)) return [];
        return v.ValueKind switch
        {
            JsonValueKind.Array => v.EnumerateArray().ToList(),
            JsonValueKind.Object => [v],
            _ => []
        };
    }

    public static IReadOnlyList<DebloatItem> Classify(IReadOnlyList<DebloatCatalogEntry> catalog,
        IEnumerable<InstalledPackage> packages, IReadOnlyDictionary<string, string> provisioned) =>
        packages
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase) // -AllUsers repete o pacote por arquitetura/usuário
            .Select(g => g.OrderByDescending(p => p.SizeBytes ?? 0).First())
            .Select(p => new DebloatItem(p, Match(catalog, p.Name), provisioned.GetValueOrDefault(p.Name)))
            .OrderBy(i => i.Category).ThenBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>Ids "Leve": só o que é claramente dispensável e fácil de reinstalar.</summary>
    public static readonly string[] LightIds =
    [
        "Clipchamp.Clipchamp", "Microsoft.MicrosoftSolitaireCollection", "Microsoft.BingNews", "Microsoft.BingWeather",
        "Microsoft.GetHelp", "Microsoft.Getstarted", "Microsoft.WindowsFeedbackHub", "Microsoft.MicrosoftOfficeHub"
    ];

    /// <summary>Quais itens um preset marca. Itens protegidos/não classificados nunca são marcados.</summary>
    public static IReadOnlyList<DebloatItem> PresetSelection(DebloatPreset preset, IEnumerable<DebloatItem> items) =>
        items.Where(i => i.IsRemovable && preset switch
        {
            DebloatPreset.Leve => i.Category == DebloatCategory.Safe && LightIds.Contains(i.Entry!.Id, StringComparer.OrdinalIgnoreCase),
            DebloatPreset.Equilibrado => i.Category == DebloatCategory.Safe,
            _ => true
        }).ToList();

    /// <summary>Plano final: mesmo que algo protegido seja passado, ele vai para "Blocked", nunca para "ToRemove".</summary>
    public static DebloatPlan BuildPlan(IEnumerable<DebloatItem> selected, bool includeProvisioned)
    {
        var list = selected.Distinct().ToList();
        return new DebloatPlan(list.Where(i => i.IsRemovable).ToList(), list.Where(i => !i.IsRemovable).ToList(), includeProvisioned);
    }
}

public sealed record DebloatResult(DebloatItem Item, bool Success, string Message);

/// <summary>
/// Lista e remove apps Appx de forma controlada. Remoção de Appx NÃO é 100% reversível por registro:
/// o desfazer reinstala pela Store (winget msstore quando há ID confirmado; senão abre a busca da Store).
/// </summary>
public sealed partial class DebloatService(TweakContext ctx) : IUndoProvider
{
    public const string UndoPrefix = "debloat:";
    private static readonly Lazy<IReadOnlyList<DebloatCatalogEntry>> CatalogCache = new(LoadCatalog);

    public static IReadOnlyList<DebloatCatalogEntry> Catalog => CatalogCache.Value;

    private static IReadOnlyList<DebloatCatalogEntry> LoadCatalog()
    {
        var asm = typeof(DebloatService).Assembly;
        var name = asm.GetManifestResourceNames().First(n => n.EndsWith("debloat.json", StringComparison.OrdinalIgnoreCase));
        using var stream = asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return DebloatRules.ParseCatalog(reader.ReadToEnd());
    }

    public const string InventoryScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        $pk = Get-AppxPackage -AllUsers | ForEach-Object {
            $size = $null
            if (-not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -ne 'System' -and $_.InstallLocation) {
                $size = (Get-ChildItem -LiteralPath $_.InstallLocation -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
            }
            [pscustomobject]@{ Name = $_.Name; PackageFullName = $_.PackageFullName; Publisher = $_.Publisher;
                NonRemovable = [bool]$_.NonRemovable; IsFramework = [bool]$_.IsFramework; Size = $size }
        }
        $prov = @(); $provErr = $null
        try { $prov = Get-AppxProvisionedPackage -Online -ErrorAction Stop | Select-Object DisplayName, PackageName }
        catch { $provErr = $_.Exception.Message }
        [pscustomobject]@{ packages = @($pk); provisioned = @($prov); provisionedError = $provErr } | ConvertTo-Json -Depth 4 -Compress
        """;

    public string? ProvisionedError { get; private set; }

    public async Task<IReadOnlyList<DebloatItem>> ListAsync()
    {
        var r = await ctx.Shell.RunPowerShellAsync(InventoryScript, TimeSpan.FromMinutes(3)).ConfigureAwait(false);
        if (!r.Success || string.IsNullOrWhiteSpace(r.StdOut))
            throw new InvalidOperationException($"Não foi possível listar os apps instalados. {r.StdErr}".Trim());
        var (packages, provisioned, error) = DebloatRules.ParseInventory(r.StdOut.Trim());
        ProvisionedError = error;
        return DebloatRules.Classify(Catalog, packages, provisioned);
    }

    public async Task<IReadOnlyList<DebloatResult>> RemoveAsync(DebloatPlan plan, IProgress<string>? progress = null)
    {
        var results = new List<DebloatResult>();
        foreach (var item in plan.ToRemove)
        {
            if (!item.IsRemovable) continue; // proteção extra: nunca remove protegido/não classificado
            progress?.Report($"Removendo {item.DisplayName}...");
            var r = await ctx.Shell.RunPowerShellMutatingAsync($"Remover app {item.DisplayName}",
                RemoveScript(item.Package.FullName, allUsers: true), TimeSpan.FromMinutes(5)).ConfigureAwait(false);
            string? onlyThisAccount = null;

            // BUG-062: num Windows recém-instalado o pacote fica registrado para contas que já não existem (a conta
            // temporária da instalação) e o -AllUsers falha com 0x80070002. Remove então desta conta, que é a da pessoa.
            if (!r.Success && !r.Simulated)
            {
                onlyThisAccount = ErrorText(r);
                ctx.Logger.Warn($"{item.DisplayName}: o Windows não removeu de todas as contas ({onlyThisAccount}); tentando só nesta conta.");
                r = await ctx.Shell.RunPowerShellMutatingAsync($"Remover app {item.DisplayName} desta conta",
                    RemoveScript(item.Package.FullName, allUsers: false), TimeSpan.FromMinutes(5)).ConfigureAwait(false);
            }

            if (r.Success && plan.IncludeProvisioned && item.ProvisionedPackageName is { } prov)
            {
                var rp = await ctx.Shell.RunPowerShellMutatingAsync($"Remover {item.DisplayName} para novos usuários",
                    ProvisionedScript(prov), TimeSpan.FromMinutes(5)).ConfigureAwait(false);
                if (!rp.Success) ctx.Logger.Warn($"{item.DisplayName}: removido do usuário, mas não do provisionamento: {ErrorText(rp)}");
            }

            if (r.Success)
            {
                if (!r.Simulated)
                    ctx.SaveCustomBackup(UndoPrefix + item.Package.Name, "store-id",
                        string.IsNullOrEmpty(item.Entry?.StoreId) ? $"search:{item.DisplayName}" : item.Entry!.StoreId,
                        $"App removido: {item.DisplayName} ({item.Package.FullName})");
                ctx.Logger.Info(r.Simulated ? $"Remoção simulada: {item.DisplayName}"
                    : onlyThisAccount is null ? $"App removido: {item.DisplayName}"
                    : $"App removido desta conta: {item.DisplayName}");
                results.Add(new DebloatResult(item, true, r.Simulated ? "Simulado." : onlyThisAccount is null ? "Removido." : RemovedThisAccount));
            }
            else
            {
                var msg = ErrorText(r);
                ctx.Logger.Error($"Falha ao remover {item.DisplayName}: {msg}");
                results.Add(new DebloatResult(item, false, msg));
            }
        }
        return results;
    }

    public const string RemovedThisAccount = "Removido desta conta (o Windows não deixou remover das outras contas do PC).";
    public const string Refused = "O Windows recusou a remoção.";
    public const string ErrorPrefix = "DEBLOAT-ERROR=";

    /// <summary>
    /// Remoção de um pacote. BUG-050/BUG-062: sem o $ProgressPreference o PowerShell manda o progresso como XML
    /// (#&lt; CLIXML) e a tela mostrava o XML; o erro sai numa linha própria, só com a mensagem do Windows.
    /// </summary>
    public static string RemoveScript(string fullName, bool allUsers) =>
        "$ProgressPreference = 'SilentlyContinue'\n" +
        $"try {{ Remove-AppxPackage -Package {Shell.PsQuote(fullName)}{(allUsers ? " -AllUsers" : string.Empty)} -ErrorAction Stop }}\n" +
        $"catch {{ Write-Output ('{ErrorPrefix}' + $_.Exception.Message); exit 1 }}";

    public static string ProvisionedScript(string packageName) =>
        "$ProgressPreference = 'SilentlyContinue'\n" +
        $"try {{ Remove-AppxProvisionedPackage -Online -PackageName {Shell.PsQuote(packageName)} -ErrorAction Stop | Out-Null }}\n" +
        $"catch {{ Write-Output ('{ErrorPrefix}' + $_.Exception.Message); exit 1 }}";

    /// <summary>Texto do erro para a tela: a mensagem do Windows, nunca o XML do PowerShell.</summary>
    public static string ErrorText(ShellResult r)
    {
        var lines = r.StdOut.Split('\n').Select(l => l.Trim())
            .Where(l => l.StartsWith(ErrorPrefix, StringComparison.Ordinal))
            .Select(l => l[ErrorPrefix.Length..].Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count > 0) return string.Join(" ", lines);
        string err = r.StdErr.Trim();
        if (err.StartsWith("#< CLIXML", StringComparison.Ordinal))
            err = string.Join(" ", ClixmlErrors().Matches(err).Select(m => DecodeClixml(m.Groups[1].Value).Trim()).Where(s => s.Length > 0));
        if (r.TimedOut && err.Length == 0) return "O Windows não respondeu a tempo.";
        return err.Length == 0 ? Refused : err;
    }

    [System.Text.RegularExpressions.GeneratedRegex("<S S=\"Error\">(.*?)</S>", System.Text.RegularExpressions.RegexOptions.Singleline)]
    private static partial System.Text.RegularExpressions.Regex ClixmlErrors();

    private static string DecodeClixml(string s) =>
        System.Net.WebUtility.HtmlDecode(s.Replace("_x000D_", string.Empty).Replace("_x000A_", " ").Replace("_x005F_", "_"));

    // --- IUndoProvider: reinstalação pela aba Restauração ---
    public bool CanUndo(string id) => id.StartsWith(UndoPrefix, StringComparison.Ordinal);

    public string DisplayName(string id)
    {
        var name = id[UndoPrefix.Length..];
        return $"App removido: {DebloatRules.Match(Catalog, name)?.Name ?? name}";
    }

    public async Task UndoAsync(string id)
    {
        var value = ctx.Backup.GetCustom(id, "store-id") ?? string.Empty;
        var name = DebloatRules.Match(Catalog, id[UndoPrefix.Length..])?.Name ?? id[UndoPrefix.Length..];
        if (value.StartsWith("search:", StringComparison.Ordinal) || value.Length == 0)
        {
            // Sem ID confirmado: abre a busca da Store para o usuário reinstalar manualmente.
            var query = Uri.EscapeDataString(value.Length > 7 ? value[7..] : name);
            if (ctx.DryRun) ctx.Logger.Simulated($"Abrir a Microsoft Store na busca por \"{name}\"");
            else Process.Start(new ProcessStartInfo($"ms-windows-store://search/?query={query}") { UseShellExecute = true })?.Dispose();
        }
        else
        {
            if (!CatalogParser.IsValidWingetId(value)) throw new InvalidOperationException("ID da Store inválido no backup.");
            var r = await ctx.Shell.RunMutatingAsync($"Reinstalar {name}", "winget.exe",
                ["install", "--id", value, "-e", "--source", "msstore", "--silent",
                 "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"],
                TimeSpan.FromMinutes(15)).ConfigureAwait(false);
            if (!r.Success && !r.Simulated)
                throw new InvalidOperationException(WingetService.Classify(value, r.ExitCode, r.StdOut + r.StdErr).Message);
        }
        if (!ctx.DryRun) ctx.Backup.RemoveTweak(id);
        ctx.Logger.Info($"Reinstalação de {name} iniciada.");
    }
}
