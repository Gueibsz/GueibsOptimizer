using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

/// <summary>Instalador de uma release do Gueibs Optimizer no GitHub: o .exe e o .sha256 publicados pelo release.yml.</summary>
public sealed record UpdateRelease(Version Version, string Tag, string SetupName, string SetupUrl, string ShaUrl, string? ApiDigest);

public enum UpdateCheckOutcome { UpdateAvailable, UpToDate, Failed }

public sealed record UpdateCheckResult(UpdateCheckOutcome Outcome, Version Current, UpdateRelease? Release, string Message);

/// <summary>
/// Procura a versão mais recente do Gueibs Optimizer na página de releases do próprio repositório no GitHub, baixa o
/// instalador, confere o SHA-256 (o .sha256 do release e, quando o GitHub informa, o digest do arquivo) e roda o
/// instalador em modo silencioso. O instalador mantém a pasta, as opções e os dados, e abre o app de novo no fim.
/// Só aceita URLs do repositório oficial; qualquer diferença no hash apaga o arquivo e nada é executado.
/// </summary>
public sealed partial class UpdateService(Logger logger, bool dryRun)
{
    public const string Repository = "Gueibsz/GueibsOptimizer";
    public const string LatestReleaseApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
    public const string AllowedPrefix = "https://github.com/" + Repository + "/releases/download/";

    /// <summary>Argumentos do instalador (Inno Setup): sem perguntas, fecha o app se ainda estiver aberto e reabre no fim.</summary>
    public static readonly string[] SilentArguments = ["/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CLOSEAPPLICATIONS", "/RELAUNCH=1"];

    private static readonly HttpClient Http = CreateClient();

    public static string DefaultDownloadDirectory => Path.Combine(AppPaths.DataDirectory, "updates");

    /// <summary>Pasta própria do app para o instalador baixado (trocável nos testes). Só ela é limpa antes de baixar.</summary>
    public string DownloadDirectory { get; init; } = DefaultDownloadDirectory;

    /// <summary>Busca o JSON da última release (trocável nos testes).</summary>
    public Func<CancellationToken, Task<string>> FetchLatestJson { get; init; } = ct => Http.GetStringAsync(LatestReleaseApi, ct);

    /// <summary>Baixa um texto (o .sha256) e um arquivo (o instalador). Trocáveis nos testes.</summary>
    public Func<string, CancellationToken, Task<string>> FetchText { get; init; } = (url, ct) => Http.GetStringAsync(url, ct);
    public Func<string, string, IProgress<double>?, CancellationToken, Task> DownloadFile { get; init; } = DownloadToFileAsync;

    /// <summary>Inicia o instalador (trocável nos testes).</summary>
    public Func<ProcessStartInfo, bool> StartProcess { get; init; } = psi => Process.Start(psi) is not null;

    private readonly Version _current = CurrentVersion();

    /// <summary>Versão em uso, sempre com 4 partes (2.8 e 2.8.0.0 comparam como iguais).</summary>
    public Version Current { get => _current; init => _current = Normalize(value); }

    [GeneratedRegex(@"^GueibsOptimizer-Setup-(\d+(?:\.\d+){0,3})\.exe$", RegexOptions.IgnoreCase)]
    private static partial Regex SetupAsset();

    [GeneratedRegex(@"^[0-9a-f]{64}$")]
    private static partial Regex Sha256Hex();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        // A API do GitHub exige um User-Agent; nome genérico, sem dados do usuário.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GueibsOptimizer");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version CurrentVersion() => Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0));

    /// <summary>2.7 e 2.7.0.0 são a mesma versão: componentes ausentes viram 0.</summary>
    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    /// <summary>"v2.8" ou "2.8.1" → versão; null se não for um número de versão.</summary>
    public static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var text = tag.Trim().TrimStart('v', 'V');
        return Regex.IsMatch(text, @"^\d+(\.\d+){1,3}$") && Version.TryParse(text, out var v) ? Normalize(v) : null;
    }

    /// <summary>
    /// Lê o JSON de releases/latest. Ignora rascunho e pré-lançamento, exige o instalador da mesma versão da tag e o .sha256
    /// dele, os dois no repositório oficial. Null se faltar algo.
    /// </summary>
    public static UpdateRelease? SelectRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
        if (root.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
        var tag = root.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        if (ParseTag(tag) is not { } version) return null;
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;

        string? setupName = null, setupUrl = null, shaUrl = null, digest = null;
        var list = assets.EnumerateArray().Select(a => (
            Name: a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
            Url: a.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "",
            Digest: a.TryGetProperty("digest", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString() : null)).ToList();

        foreach (var a in list)
        {
            var m = SetupAsset().Match(a.Name);
            if (!m.Success || ParseTag(m.Groups[1].Value) != version || !IsOfficialUrl(a.Url, a.Name)) continue;
            setupName = a.Name; setupUrl = a.Url;
            digest = a.Digest is { } dg && dg.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? dg[7..].ToLowerInvariant() : null;
            break;
        }
        if (setupName is null) return null;
        foreach (var a in list)
            if (a.Name.Equals(setupName + ".sha256", StringComparison.OrdinalIgnoreCase) && IsOfficialUrl(a.Url, a.Name)) shaUrl = a.Url;
        return shaUrl is null ? null : new UpdateRelease(version, tag!, setupName, setupUrl!, shaUrl, digest);
    }

    public static bool IsOfficialUrl(string url, string name) =>
        url.StartsWith(AllowedPrefix, StringComparison.Ordinal) && url.EndsWith("/" + name, StringComparison.Ordinal) && !url.Contains("..", StringComparison.Ordinal);

    /// <summary>"&lt;hash&gt;  GueibsOptimizer-Setup-2.8.exe" → hash em minúsculas, se o nome for o do instalador.</summary>
    public static string? ParseShaFile(string text, string setupName)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (line is null) return null;
        var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var hash = parts[0].ToLowerInvariant();
        if (!Sha256Hex().IsMatch(hash)) return null;
        if (parts.Length == 2 && !parts[1].TrimStart('*').Equals(setupName, StringComparison.OrdinalIgnoreCase)) return null;
        return hash;
    }

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default)
    {
        string json;
        try { json = await FetchLatestJson(ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.Warn($"Atualização: não consegui falar com o GitHub: {ex.Message}");
            return new(UpdateCheckOutcome.Failed, Current, null, "Não consegui falar com o GitHub. Confira a internet e tente de novo.");
        }

        UpdateRelease? release;
        try { release = SelectRelease(json); }
        catch (JsonException) { release = null; }
        if (release is null)
            return new(UpdateCheckOutcome.Failed, Current, null, "A última versão no GitHub não tem o instalador e o arquivo .sha256 esperados.");

        logger.Info($"Atualização: versão atual {Current}, última no GitHub {release.Tag}.");
        return release.Version > Current
            ? new(UpdateCheckOutcome.UpdateAvailable, Current, release, $"Versão {Display(release.Version)} disponível (você tem a {Display(Current)}).")
            : new(UpdateCheckOutcome.UpToDate, Current, release, $"Você já tem a versão mais recente ({Display(Current)}).");
    }

    /// <summary>2.8.0.0 → "2.8"; 2.8.1.0 → "2.8.1".</summary>
    public static string Display(Version v) =>
        v.Revision > 0 ? v.ToString(4) : v.Build > 0 ? v.ToString(3) : v.ToString(2);

    /// <summary>
    /// Baixa o instalador, confere o SHA-256 e devolve o caminho do arquivo pronto para rodar. Lança com mensagem clara se
    /// o hash não bater (o arquivo é apagado). Em simulação não baixa nada e devolve null.
    /// </summary>
    public async Task<string?> DownloadAsync(UpdateRelease release, IProgress<double>? progress, CancellationToken ct = default)
    {
        if (dryRun)
        {
            logger.Simulated($"Baixaria {release.SetupName} de {release.SetupUrl} e conferiria o SHA-256.");
            return null;
        }

        var expected = ParseShaFile(await FetchText(release.ShaUrl, ct).ConfigureAwait(false), release.SetupName)
            ?? throw new InvalidOperationException("O arquivo .sha256 do release não está no formato esperado. Nada foi instalado.");
        if (release.ApiDigest is { } digest && !digest.Equals(expected, StringComparison.Ordinal))
            throw new InvalidOperationException("O SHA-256 do arquivo .sha256 não bate com o informado pelo GitHub. Nada foi instalado.");

        Directory.CreateDirectory(DownloadDirectory);
        foreach (var old in Directory.EnumerateFiles(DownloadDirectory))
            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }

        string final = Path.Combine(DownloadDirectory, release.SetupName);
        string temp = final + ".download";
        await DownloadFile(release.SetupUrl, temp, progress, ct).ConfigureAwait(false);

        string actual;
        await using (var stream = File.OpenRead(temp))
            actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false)).ToLowerInvariant();
        if (actual != expected)
        {
            File.Delete(temp);
            throw new InvalidOperationException($"O SHA-256 do instalador baixado não confere (esperado {expected}, veio {actual}). O arquivo foi apagado e nada foi instalado.");
        }
        File.Move(temp, final, overwrite: true);
        logger.Info($"Atualização: {release.SetupName} baixado e conferido (SHA-256 {actual}).");
        return final;
    }

    /// <summary>Roda o instalador em modo silencioso. Em simulação só registra o que seria feito.</summary>
    public bool StartInstaller(string? setupPath)
    {
        if (dryRun || setupPath is null)
        {
            logger.Simulated($"Executaria o instalador com {string.Join(' ', SilentArguments)} e fecharia o app.");
            return false;
        }
        var psi = new ProcessStartInfo(setupPath) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(setupPath)! };
        foreach (var a in SilentArguments) psi.ArgumentList.Add(a);
        bool started = StartProcess(psi);
        logger.Info(started ? $"Atualização: instalador iniciado ({Path.GetFileName(setupPath)})." : "Atualização: o instalador não iniciou.");
        return started;
    }

    private static async Task DownloadToFileAsync(string url, string path, IProgress<double>? progress, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        long? total = response.Content.Headers.ContentLength;
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = File.Create(path);
        var buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            done += read;
            if (total > 0) progress?.Report(done * 100.0 / total.Value);
        }
    }
}
