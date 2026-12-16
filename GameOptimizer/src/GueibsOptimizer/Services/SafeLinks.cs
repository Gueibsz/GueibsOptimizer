using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

public sealed class SourcesFile
{
    public int Version { get; set; } = 1;
    public string Notes { get; set; } = string.Empty;
    public List<string> Hosts { get; set; } = [];
    public List<string> Settings { get; set; } = [];
}

/// <summary>
/// Fase 13: o app só abre links de uma allowlist (Data/sources.json, e os sites oficiais de periféricos em
/// Data/peripheral-sources.json): https de um host listado ou uma tela exata das Configurações. Nada é baixado.
/// O navegador abre SEM a elevação do app (como o Explorer, BUG-044).
/// </summary>
public static class SafeLinks
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static readonly Lazy<SourcesFile> Default = new(() => Parse(ReadEmbedded("sources.json")));

    /// <summary>Hosts extras (sites oficiais de periféricos), somados por <see cref="PeripheralSources"/>.</summary>
    private static readonly HashSet<string> ExtraHosts = new(StringComparer.OrdinalIgnoreCase);

    public static SourcesFile Parse(string json)
    {
        SourcesFile? f;
        try { f = JsonSerializer.Deserialize<SourcesFile>(json, Options); }
        catch (JsonException ex) { throw new InvalidDataException($"sources.json inválido: {ex.Message}"); }
        if (f is null) throw new InvalidDataException("sources.json vazio");
        foreach (var h in f.Hosts)
            if (h.Length == 0 || h.Contains('/') || h.Contains(':') || h.Contains('*')) throw new InvalidDataException($"host inválido: {h}");
        foreach (var s in f.Settings)
            if (!s.StartsWith("ms-settings:", StringComparison.Ordinal) || s.Contains(' ')) throw new InvalidDataException($"tela inválida: {s}");
        if (f.Hosts.Count != f.Hosts.Distinct(StringComparer.OrdinalIgnoreCase).Count()) throw new InvalidDataException("host repetido");
        return f;
    }

    public static string ReadEmbedded(string file)
    {
        var asm = Assembly.GetExecutingAssembly();
        var res = asm.GetManifestResourceNames().First(n => n.EndsWith(".Data." + file, StringComparison.OrdinalIgnoreCase));
        using var reader = new StreamReader(asm.GetManifestResourceStream(res)!);
        return reader.ReadToEnd();
    }

    internal static void AddHosts(IEnumerable<string> hosts)
    {
        lock (ExtraHosts) foreach (var h in hosts) ExtraHosts.Add(h);
    }

    public static bool IsAllowed(string url, SourcesFile? sources = null)
    {
        var f = sources ?? Default.Value;
        if (url.StartsWith("ms-settings:", StringComparison.Ordinal)) return f.Settings.Contains(url, StringComparer.Ordinal);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo)) return false;
        if (f.Hosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase)) return true;
        lock (ExtraHosts) return sources is null && ExtraHosts.Contains(uri.Host);
    }

    /// <summary>Abre o link se estiver na allowlist. Retorna false (e registra no log) se for recusado ou falhar.</summary>
    public static bool Open(string url, Logger logger)
    {
        if (!IsAllowed(url))
        {
            logger.Warn($"Link fora da allowlist, não aberto: {url}");
            return false;
        }
        try
        {
            if (UnelevatedLauncher.HasUnelevatedToken())
            {
                var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                if (UnelevatedLauncher.Start(explorer, $"\"{url}\"", m => logger.Warn(m)) is not null) return true;
            }
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            logger.Error($"Não foi possível abrir {url}", ex);
            return false;
        }
    }
}
