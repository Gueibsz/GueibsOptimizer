using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

/// <param name="DependenciesUrl">DesktopAppInstaller_Dependencies.zip da mesma release (VCLibs e Windows App Runtime); null se faltar.</param>
public sealed record AppInstallerAsset(string Tag, string FileName, string Url, string? DependenciesUrl);

/// <summary>Resultado da instalação do Instalador de Aplicativo. Message é texto da tela (passa pelo Tr, uma chave por linha).</summary>
public sealed record AppInstallerResult(bool Success, string Message, bool Simulated = false);

/// <summary>Instala o winget quando ele falta (BUG-058). Interface para os testes trocarem a instalação real.</summary>
public interface IWingetBootstrapper
{
    Task<AppInstallerResult> InstallAsync(CancellationToken ct = default);
}

/// <summary>
/// Instala o "Instalador de Aplicativo" (que traz o winget) sem passar pela Microsoft Store (BUG-058).
/// O pacote e as dependências (DesktopAppInstaller_Dependencies.zip: VCLibs e Windows App Runtime) vêm só da página oficial
/// de releases da Microsoft no GitHub (microsoft/winget-cli). Cada pacote só é instalado se a assinatura digital for válida e
/// da Microsoft Corporation; senão é apagado. A instalação usa Add-AppxPackage pelo PowerShell com -EncodedCommand, e os
/// caminhos passam por Shell.PsQuote. Dependência já instalada (mesma versão ou mais nova) é ignorada pelo próprio Windows.
/// </summary>
public sealed partial class AppInstallerInstaller(Logger logger, Shell shell, bool dryRun) : IWingetBootstrapper
{
    public const string ReleasesApi = "https://api.github.com/repos/microsoft/winget-cli/releases/latest";
    public const string AllowedPrefix = "https://github.com/microsoft/winget-cli/releases/download/";
    public const string DependenciesAssetName = "DesktopAppInstaller_Dependencies.zip";

    public const string MsgSimulated = "Simulação: o Instalador de Aplicativo (winget) seria baixado da Microsoft e instalado.";
    public const string MsgInstalled = "Instalador de Aplicativo (winget) instalado.";
    public const string MsgNoAsset = "Não encontrei o pacote oficial do Instalador de Aplicativo na página da Microsoft no GitHub.";
    public const string MsgBadSignature = "O arquivo baixado não tem uma assinatura válida da Microsoft. Ele foi apagado e nada foi instalado.";
    public const string MsgInstallRefused = "O Windows recusou a instalação do pacote.";
    public const string MsgDownloadFailed = "Não foi possível baixar o pacote. Confira a conexão com a internet.";
    public const string MsgDetail = "Detalhe: {0}";

    private static readonly HttpClient Http = CreateClient();

    public static string ToolsDirectory => Path.Combine(AppPaths.DataDirectory, "tools", "AppInstaller");

    [GeneratedRegex(@"^Microsoft\.DesktopAppInstaller_8wekyb3d8bbwe\.msixbundle$", RegexOptions.IgnoreCase)]
    private static partial Regex BundleName();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        // A API do GitHub exige um User-Agent; usamos um nome genérico, sem dados do usuário.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GueibsOptimizer");
        return client;
    }

    /// <summary>Escolhe o .msixbundle do Instalador de Aplicativo na release, só com URL do repositório oficial.</summary>
    public static AppInstallerAsset? SelectBundle(string releaseJson)
    {
        using var doc = JsonDocument.Parse(releaseJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True) return null;
        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) return null;
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        string tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? string.Empty : string.Empty;

        (string Name, string Url)? bundle = null;
        string? dependencies = null;
        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
            var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? string.Empty : string.Empty;
            if (!url.StartsWith(AllowedPrefix, StringComparison.Ordinal) || !url.EndsWith("/" + name, StringComparison.Ordinal)) continue;
            if (bundle is null && BundleName().IsMatch(name)) bundle = (name, url);
            else if (dependencies is null && string.Equals(name, DependenciesAssetName, StringComparison.OrdinalIgnoreCase)) dependencies = url;
        }
        return bundle is { } b ? new AppInstallerAsset(tag, b.Name, b.Url, dependencies) : null;
    }

    /// <summary>
    /// Pacotes x64 do zip de dependências (ex.: "x64/Microsoft.VCLibs.140.00_14.0.33519.0_x64.appx"). Só .appx e .msix
    /// dentro de uma pasta "x64"; outras arquiteturas e outros arquivos ficam de fora.
    /// </summary>
    public static IReadOnlyList<string> SelectDependencyEntries(IEnumerable<string> entryNames) =>
        entryNames
            .Where(e => e.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries) is { Length: >= 2 } parts &&
                        parts[..^1].Any(p => string.Equals(p, "x64", StringComparison.OrdinalIgnoreCase)) &&
                        (parts[^1].EndsWith(".appx", StringComparison.OrdinalIgnoreCase) || parts[^1].EndsWith(".msix", StringComparison.OrdinalIgnoreCase)))
            .ToList();

    /// <summary>
    /// Assinante aceito: a organização (O=) tem que ser exatamente "Microsoft Corporation". Nome parecido
    /// ("Microsoft Corporation Ltd") ou só no CN não serve.
    /// </summary>
    public static bool IsMicrosoftSigner(string? signer) =>
        !string.IsNullOrWhiteSpace(signer) &&
        signer.Split(',').Select(p => p.Trim()).Any(p => string.Equals(p, "O=Microsoft Corporation", StringComparison.Ordinal));

    public async Task<AppInstallerResult> InstallAsync(CancellationToken ct = default)
    {
        if (dryRun)
        {
            logger.Simulated($"Baixar o Instalador de Aplicativo de {AllowedPrefix} (assinatura da Microsoft conferida) e instalar com Add-AppxPackage");
            return new AppInstallerResult(true, MsgSimulated, Simulated: true);
        }

        try
        {
            string json = await Http.GetStringAsync(new Uri(ReleasesApi), ct).ConfigureAwait(false);
            var asset = SelectBundle(json);
            if (asset is null)
            {
                logger.Warn("Instalador de Aplicativo: pacote oficial não encontrado na release do winget-cli.");
                return new AppInstallerResult(false, MsgNoAsset);
            }

            // Pasta limpa a cada tentativa: nada de pacote velho ou de outra origem entra na instalação.
            if (Directory.Exists(ToolsDirectory)) Directory.Delete(ToolsDirectory, recursive: true);
            Directory.CreateDirectory(ToolsDirectory);

            var dependencies = new List<string>();
            if (asset.DependenciesUrl is { } depsUrl)
            {
                string zip = Path.Combine(ToolsDirectory, DependenciesAssetName);
                await DownloadAsync(depsUrl, zip, ct).ConfigureAwait(false);
                string depsDir = Path.Combine(ToolsDirectory, "deps");
                Directory.CreateDirectory(depsDir);
                using (var archive = ZipFile.OpenRead(zip))
                {
                    var wanted = SelectDependencyEntries(archive.Entries.Select(e => e.FullName)).ToHashSet(StringComparer.Ordinal);
                    foreach (var entry in archive.Entries.Where(e => wanted.Contains(e.FullName)))
                    {
                        // Só o nome do arquivo, numa pasta própria: caminho do zip nunca sai de depsDir.
                        string target = Path.Combine(depsDir, Path.GetFileName(entry.FullName));
                        entry.ExtractToFile(target, overwrite: true);
                        if (!IsSignedByMicrosoft(target)) return BadSignature(target);
                        dependencies.Add(target);
                    }
                }
                TryDelete(zip);
                if (dependencies.Count == 0) logger.Warn("Instalador de Aplicativo: o zip de dependências não tinha pacotes x64.");
            }
            else logger.Warn("Instalador de Aplicativo: a release não trouxe o zip de dependências; instalando só o pacote.");

            string bundle = Path.Combine(ToolsDirectory, asset.FileName);
            await DownloadAsync(asset.Url, bundle, ct).ConfigureAwait(false);
            if (!IsSignedByMicrosoft(bundle)) return BadSignature(bundle);

            var r = await AddPackageAsync(bundle, dependencies, ct).ConfigureAwait(false);
            TryDeleteDirectory(ToolsDirectory);
            if (!r.Success) return Refused(r);

            logger.Info($"Instalador de Aplicativo {asset.Tag} instalado (pacote oficial da Microsoft, {dependencies.Count} dependência(s), assinaturas conferidas).");
            return new AppInstallerResult(true, MsgInstalled);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException
                                       or UnauthorizedAccessException or InvalidDataException)
        {
            if (ct.IsCancellationRequested) throw;
            logger.Error("Não foi possível baixar o Instalador de Aplicativo", ex);
            TryDeleteDirectory(ToolsDirectory);
            return new AppInstallerResult(false, MsgDownloadFailed);
        }
    }

    private AppInstallerResult BadSignature(string path)
    {
        logger.Warn($"Pacote {Path.GetFileName(path)} recusado: assinatura inválida ou de outro fabricante (assinante: {Authenticode.SignerName(path) ?? "nenhum"}). Nada foi instalado.");
        TryDeleteDirectory(ToolsDirectory);
        return new AppInstallerResult(false, MsgBadSignature);
    }

    private static bool IsSignedByMicrosoft(string path) => Authenticode.IsTrusted(path) && IsMicrosoftSigner(Authenticode.SignerName(path));

    private AppInstallerResult Refused(ShellResult r)
    {
        string detail = (r.StdErr.Length > 0 ? r.StdErr : r.StdOut).Trim();
        if (detail.Length > 300) detail = detail[..300] + "…";
        logger.Warn($"Add-AppxPackage recusou o pacote (código {r.ExitCode}): {detail}");
        return new AppInstallerResult(false, detail.Length == 0
            ? MsgInstallRefused
            : MsgInstallRefused + "\n" + string.Format(System.Globalization.CultureInfo.InvariantCulture, MsgDetail, detail.ReplaceLineEndings(" ")));
    }

    /// <summary>Script do Add-AppxPackage: caminhos só por Shell.PsQuote; dependências em -DependencyPath.</summary>
    public static string AddPackageScript(string bundle, IReadOnlyList<string> dependencies)
    {
        string script = "$ProgressPreference = 'SilentlyContinue'\n" + $"Add-AppxPackage -Path {Shell.PsQuote(bundle)}";
        if (dependencies.Count > 0) script += " -DependencyPath @(" + string.Join(", ", dependencies.Select(Shell.PsQuote)) + ")";
        return script + " -ErrorAction Stop";
    }

    private Task<ShellResult> AddPackageAsync(string bundle, IReadOnlyList<string> dependencies, CancellationToken ct) =>
        shell.RunPowerShellMutatingAsync("Instalar o Instalador de Aplicativo (winget)", AddPackageScript(bundle, dependencies),
            TimeSpan.FromMinutes(10), ct);

    private static async Task DownloadAsync(string url, string target, CancellationToken ct)
    {
        using var response = await Http.GetAsync(new Uri(url), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = File.Create(target);
        await input.CopyToAsync(output, ct).ConfigureAwait(false);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// O que a tela faz quando o winget falta (BUG-058): oferece instalar em um clique, instala e confere de novo.
/// A Microsoft Store fica só como segunda opção, se a instalação direta falhar.
/// </summary>
public sealed class WingetBootstrap(WingetService winget, IWingetBootstrapper installer, IDialogService dialogs, Logger logger)
{
    public const string Title = "winget não encontrado";
    public const string AskInstall =
        "O instalador de pacotes do Windows (winget) não foi encontrado.\n\n" +
        "Posso instalar agora o Instalador de Aplicativo da Microsoft, que traz o winget?\n" +
        "Ele é baixado da página oficial da Microsoft e só é instalado se a assinatura digital da Microsoft for válida.";
    public const string InstalledButNotVisible =
        "O Instalador de Aplicativo foi instalado, mas o winget ainda não respondeu.\n" +
        "Feche e abra o Gueibs Optimizer e tente de novo.";
    public const string AskStore = "Abrir a página do Instalador de Aplicativo na Microsoft Store?";
    public const string ResultTitle = "Instalador de Aplicativo";

    /// <summary>Abre a página da Store (trocado nos testes).</summary>
    public Action OpenStore { get; init; } = () =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(WingetService.AppInstallerStoreLink) { UseShellExecute = true })?.Dispose();

    public async Task<bool> EnsureAsync(CancellationToken ct = default)
    {
        if (await winget.IsAvailableAsync().ConfigureAwait(true)) return true;
        if (!dialogs.Confirm(Title, AskInstall)) return false;

        var result = await installer.InstallAsync(ct).ConfigureAwait(true);
        if (result.Simulated)
        {
            dialogs.Info(ResultTitle, result.Message);
            return false;
        }
        if (result.Success)
        {
            if (await winget.IsAvailableAsync().ConfigureAwait(true)) return true;
            dialogs.Info(ResultTitle, InstalledButNotVisible);
            return false;
        }

        if (dialogs.Confirm(ResultTitle, result.Message + "\n\n" + AskStore))
        {
            try { OpenStore(); }
            catch (Exception ex) { logger.Error("Não foi possível abrir a Microsoft Store", ex); }
        }
        return false;
    }
}
