using System.IO;
using System.Runtime.InteropServices;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

public enum CleanupKind
{
    UserTemp,
    WindowsTemp,
    ShaderCache,
    WindowsUpdate,
    RecycleBin,
    BrowserCache
}

/// <param name="Browsers">Só no cache de navegadores: de qual navegador é cada pasta (para pular o que estiver aberto).</param>
public sealed record CleanupCategory(CleanupKind Kind, string Name, string Description, IReadOnlyList<string> Paths, bool DefaultSelected,
    TimeSpan? MinAge = null, IReadOnlyList<BrowserCacheDir>? Browsers = null);

/// <summary>Pasta de cache de um navegador e o processo que precisa estar fechado para limpá-la.</summary>
public sealed record BrowserCacheDir(string Browser, string Process, string Path);

public sealed record CleanupEstimate(CleanupCategory Category, long Bytes, int Files);

/// <param name="SkippedOpen">Navegadores pulados porque estavam abertos (o cache deles fica para a próxima limpeza).</param>
public sealed record CleanupResult(long FreedBytes, int DeletedFiles, int SkippedFiles, bool Simulated, IReadOnlyList<string>? SkippedOpen = null);

/// <summary>
/// Limpeza de temporários e caches. Não apaga Prefetch. Arquivos em uso são ignorados sem travar,
/// e junções/links simbólicos nunca são seguidos.
/// </summary>
public sealed class CleanupService(Shell shell, Logger logger, bool dryRun)
{
    /// <summary>Diz se um processo está aberto (trocado nos testes).</summary>
    public Func<string, bool> IsProcessRunning { get; init; } = name => System.Diagnostics.Process.GetProcessesByName(name).Length > 0;

    /// <summary>
    /// Idade mínima de um temporário para ser apagado (BUG-039): arquivo ou pasta criado/alterado há menos que isso pode
    /// ser de um programa aberto (instalador extraindo, pasta de trabalho de outro app) e fica.
    /// </summary>
    public static readonly TimeSpan TempMinAge = TimeSpan.FromHours(24);

    public static IReadOnlyList<CleanupCategory> Categories()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var browsers = BrowserCacheDirs(local);
        return
        [
            new(CleanupKind.UserTemp, "Temporários do usuário", "Arquivos em %TEMP% deixados por programas.", [Path.GetTempPath()], true, TempMinAge),
            new(CleanupKind.WindowsTemp, "Temporários do Windows", @"Arquivos em C:\Windows\Temp.", [Path.Combine(windows, "Temp")], true, TempMinAge),
            new(CleanupKind.ShaderCache, "Cache de shaders", "DirectX (D3DSCache), NVIDIA e AMD. É recriado pelos jogos; a primeira partida pode ter travadinhas.",
                [
                    Path.Combine(local, "D3DSCache"),
                    Path.Combine(local, "NVIDIA", "DXCache"),
                    Path.Combine(local, "NVIDIA", "GLCache"),
                    Path.Combine(local, "AMD", "DxCache"),
                    Path.Combine(local, "AMD", "DxcCache"),
                    Path.Combine(local, "AMD", "VkCache")
                ], true),
            new(CleanupKind.WindowsUpdate, "Cache do Windows Update", "Downloads já instalados em SoftwareDistribution\\Download. O serviço é parado e reiniciado.",
                [Path.Combine(windows, "SoftwareDistribution", "Download")], false),
            new(CleanupKind.RecycleBin, "Lixeira", "Esvazia a lixeira de todas as unidades (não pode ser desfeito).", [], false),
            new(CleanupKind.BrowserCache, "Cache de navegadores",
                "Cache de páginas, de scripts e da GPU do Chrome, Edge, Brave e Firefox. Histórico, senhas, cookies e abas não são tocados. Navegador aberto é pulado. Os sites carregam um pouco mais devagar na primeira visita.",
                browsers.Select(d => d.Path).ToList(), false, Browsers: browsers)
        ];
    }

    /// <summary>Navegadores Chromium: nome, processo e pasta "User Data" dentro de %LOCALAPPDATA%.</summary>
    private static readonly (string Browser, string Process, string[] UserData)[] Chromium =
    [
        ("Chrome", "chrome", ["Google", "Chrome", "User Data"]),
        ("Edge", "msedge", ["Microsoft", "Edge", "User Data"]),
        ("Brave", "brave", ["BraveSoftware", "Brave-Browser", "User Data"])
    ];

    /// <summary>Só as subpastas de cache do perfil Chromium; Histórico, Login Data, Cookies e Sessions ficam fora delas.</summary>
    public static readonly string[] ChromiumCacheFolders = ["Cache", "Code Cache", "GPUCache"];

    /// <summary>
    /// Pastas de cache que existem neste PC, em todos os perfis (Default, Profile 1...): as subpastas de cache dos
    /// navegadores Chromium e a cache2 do Firefox. Nunca a pasta do perfil inteira.
    /// </summary>
    public static IReadOnlyList<BrowserCacheDir> BrowserCacheDirs(string localAppData)
    {
        var result = new List<BrowserCacheDir>();
        foreach (var (browser, process, parts) in Chromium)
        {
            string userData = Path.Combine([localAppData, .. parts]);
            foreach (var profile in SafeDirectories(userData))
            {
                string name = Path.GetFileName(profile);
                if (!name.Equals("Default", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var folder in ChromiumCacheFolders)
                {
                    string dir = Path.Combine(profile, folder);
                    if (Directory.Exists(dir)) result.Add(new BrowserCacheDir(browser, process, dir));
                }
            }
        }
        foreach (var profile in SafeDirectories(Path.Combine(localAppData, "Mozilla", "Firefox", "Profiles")))
        {
            string dir = Path.Combine(profile, "cache2");
            if (Directory.Exists(dir)) result.Add(new BrowserCacheDir("Firefox", "firefox", dir));
        }
        return result;
    }

    private static IEnumerable<string> SafeDirectories(string root)
    {
        if (!Directory.Exists(root)) return [];
        try
        {
            return Directory.EnumerateDirectories(root, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    public Task<IReadOnlyList<CleanupEstimate>> EstimateAsync(IEnumerable<CleanupCategory> categories) =>
        Task.Run<IReadOnlyList<CleanupEstimate>>(() => categories.Select(Estimate).ToList());

    public static CleanupEstimate Estimate(CleanupCategory category)
    {
        if (category.Kind == CleanupKind.RecycleBin)
        {
            var (bytes, items) = QueryRecycleBin();
            return new CleanupEstimate(category, bytes, (int)items);
        }
        long total = 0;
        int files = 0;
        foreach (var path in category.Paths)
            foreach (var file in EnumerateFilesSafe(path))
            {
                try
                {
                    var info = new FileInfo(file);
                    if (IsRecent(info, category.MinAge)) continue;
                    total += info.Length;
                    files++;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        return new CleanupEstimate(category, total, files);
    }

    public async Task<CleanupResult> CleanAsync(IEnumerable<CleanupCategory> categories, CancellationToken ct = default)
    {
        long freed = 0;
        int deleted = 0, skipped = 0;
        var skippedOpen = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var category in categories)
        {
            ct.ThrowIfCancellationRequested();
            if (category.Kind == CleanupKind.RecycleBin)
            {
                var (bytes, items) = QueryRecycleBin();
                if (dryRun) { logger.Simulated($"Esvaziar lixeira ({MemoryCleanResult.FormatBytes((ulong)bytes)})"); continue; }
                if (EmptyRecycleBin()) { freed += bytes; deleted += (int)items; }
                continue;
            }

            bool stopUpdate = category.Kind == CleanupKind.WindowsUpdate;
            if (stopUpdate)
                await shell.RunMutatingAsync("Parar Windows Update", "net.exe", ["stop", "wuauserv"], TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
            try
            {
                foreach (var path in category.Paths)
                {
                    if (category.Browsers?.FirstOrDefault(b => SamePath(b.Path, path)) is { } browser && IsProcessRunning(browser.Process))
                    {
                        // Navegador aberto mantém o cache em uso e o reescreve: pula, em vez de apagar pela metade.
                        if (skippedOpen.Add(browser.Browser)) logger.Warn($"Cache do {browser.Browser} pulado: o navegador está aberto.");
                        continue;
                    }
                    var r = await Task.Run(() => CleanDirectory(path, dryRun, logger, category.MinAge), ct).ConfigureAwait(false);
                    freed += r.FreedBytes; deleted += r.DeletedFiles; skipped += r.SkippedFiles;
                }
            }
            finally
            {
                if (stopUpdate)
                    await shell.RunMutatingAsync("Iniciar Windows Update", "net.exe", ["start", "wuauserv"], TimeSpan.FromMinutes(2), CancellationToken.None).ConfigureAwait(false);
            }
        }
        logger.Info(dryRun
            ? $"Simulação de limpeza: {MemoryCleanResult.FormatBytes((ulong)freed)} seriam liberados."
            : $"Limpeza: {MemoryCleanResult.FormatBytes((ulong)freed)} liberados, {deleted} arquivos apagados, {skipped} em uso ignorados.");
        return new CleanupResult(freed, deleted, skipped, dryRun, skippedOpen.Count == 0 ? null : skippedOpen.ToList());
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Apaga o conteúdo da pasta (não a pasta). Em uso/sem permissão = ignorado. Com <paramref name="minAge"/>, arquivo e
    /// pasta mais novos que isso ficam (podem ser de um programa aberto) e nem entram na conta.
    /// </summary>
    public static CleanupResult CleanDirectory(string root, bool dryRun, Logger logger, TimeSpan? minAge = null)
    {
        long freed = 0;
        int deleted = 0, skipped = 0;
        if (!Directory.Exists(root)) return new CleanupResult(0, 0, 0, dryRun);

        foreach (var file in EnumerateFilesSafe(root).ToList())
        {
            long size;
            try
            {
                var info = new FileInfo(file);
                if (IsRecent(info, minAge)) continue;
                size = info.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; continue; }

            if (dryRun) { freed += size; deleted++; continue; }
            try
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
                freed += size;
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped++;
            }
        }

        if (dryRun)
        {
            logger.Simulated($"Limpar {root}: {deleted} arquivos, {MemoryCleanResult.FormatBytes((ulong)freed)}");
        }
        else
        {
            // Remove subpastas que ficaram vazias (da mais profunda para a mais rasa).
            foreach (var dir in EnumerateDirectoriesSafe(root).OrderByDescending(d => d.Length))
            {
                try { if (!IsRecent(new DirectoryInfo(dir), minAge) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        return new CleanupResult(freed, deleted, skipped, dryRun);
    }

    /// <summary>Criado ou alterado há menos de <paramref name="minAge"/> (a maior das duas datas: extrações mantêm a data antiga de alteração).</summary>
    private static bool IsRecent(FileSystemInfo info, TimeSpan? minAge)
    {
        if (minAge is not { } age || age <= TimeSpan.Zero) return false;
        var newest = info.LastWriteTimeUtc > info.CreationTimeUtc ? info.LastWriteTimeUtc : info.CreationTimeUtc;
        return DateTime.UtcNow - newest < age;
    }

    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint // nunca segue junções/links
    };

    private static IEnumerable<string> EnumerateFilesSafe(string root)
    {
        if (!Directory.Exists(root)) return [];
        try { return Directory.EnumerateFiles(root, "*", Options).Where(f => !IsProtected(root, f)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static IEnumerable<string> EnumerateDirectoriesSafe(string root)
    {
        try { return Directory.EnumerateDirectories(root, "*", Options).Where(d => !IsProtected(root, d)).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// Pastas que nunca são limpas: a extração dos executáveis .NET de arquivo único (%TEMP%\.net, ou
    /// DOTNET_BUNDLE_EXTRACT_BASE_DIR). O próprio Gueibs Optimizer publicado roda de lá; apagar as DLLs nativas
    /// extraídas derruba o app (e outros apps .NET abertos) ao fechar, com DllNotFoundException.
    /// </summary>
    public static bool IsProtected(string root, string path)
    {
        string full = Path.GetFullPath(path);
        string rootFull = Path.GetFullPath(root).TrimEnd('\\') + "\\";
        if (Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR") is { Length: > 0 } extract &&
            (full + "\\").StartsWith(Path.GetFullPath(extract).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return false;
        var relative = full[rootFull.Length..];
        return relative.Equals(".net", StringComparison.OrdinalIgnoreCase) ||
               relative.StartsWith(".net\\", StringComparison.OrdinalIgnoreCase);
    }

    private static (long Bytes, long Items) QueryRecycleBin()
    {
        var info = new ShQueryRbInfo { cbSize = Marshal.SizeOf<ShQueryRbInfo>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? (info.i64Size, info.i64NumItems) : (0, 0);
    }

    private static bool EmptyRecycleBin()
    {
        const uint noConfirmation = 0x1, noProgress = 0x2, noSound = 0x4;
        int hr = SHEmptyRecycleBin(IntPtr.Zero, null, noConfirmation | noProgress | noSound);
        return hr == 0 || hr == unchecked((int)0x8000FFFF); // E_UNEXPECTED = lixeira já vazia
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ShQueryRbInfo
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? rootPath, ref ShQueryRbInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? rootPath, uint flags);
}
