using System.IO;
using System.Text.RegularExpressions;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

public enum InstallOutcome
{
    Installed,
    AlreadyInstalled,
    RebootRequired,
    Failed,
    Simulated,
    /// <summary>Atualizar: havia versão nova e ela foi instalada.</summary>
    Updated,
    /// <summary>Atualizar: já estava na versão mais recente.</summary>
    UpToDate,
    /// <summary>Desinstalar: o programa saiu do PC (ou já não estava instalado).</summary>
    Uninstalled
}

public sealed record InstallResult(string Id, InstallOutcome Outcome, int ExitCode, string Message)
{
    public string OutcomeText => Outcome switch
    {
        InstallOutcome.Installed => "Instalado",
        InstallOutcome.AlreadyInstalled => "Já instalado",
        InstallOutcome.RebootRequired => "Instalado (reinício necessário)",
        InstallOutcome.Simulated => "Simulado",
        InstallOutcome.Updated => "Atualizado",
        InstallOutcome.UpToDate => "Já atualizado",
        InstallOutcome.Uninstalled => "Desinstalado",
        _ => "Falhou"
    };
}

public sealed record UpgradeCandidate(string Name, string Id, string Version, string Available);

/// <summary>
/// Instalação e atualização via winget. Ids são validados antes de virar argumento e passados
/// por ArgumentList. Códigos de saída do winget (HRESULT) são traduzidos para mensagens claras.
/// </summary>
public sealed class WingetService(Shell shell, Logger logger)
{
    public const string AppInstallerStoreLink = "ms-windows-store://pdp/?productid=9NBLGGH4NNS1";

    // Códigos documentados do winget (AppInstallerErrors).
    private const int UpdateNotApplicable = unchecked((int)0x8A15002B);
    private const int NoApplicationsFound = unchecked((int)0x8A150014);
    private const int PackageAlreadyInstalled = unchecked((int)0x8A150061);
    private const int InstallPackageInUse = unchecked((int)0x8A150101);
    private const int InstallInProgress = unchecked((int)0x8A150102);
    private const int InstallFileInUse = unchecked((int)0x8A150103);
    private const int InstallMissingDependency = unchecked((int)0x8A150104);
    private const int InstallDiskFull = unchecked((int)0x8A150105);
    private const int InstallInsufficientMemory = unchecked((int)0x8A150106);
    private const int InstallNoNetwork = unchecked((int)0x8A150107);
    private const int InstallRebootRequiredToFinish = unchecked((int)0x8A150109);
    private const int InstallRebootRequiredToInstall = unchecked((int)0x8A15010A);
    private const int InstallRebootInitiated = unchecked((int)0x8A15010B);
    private const int InstallCancelledByUser = unchecked((int)0x8A15010C);
    private const int InstallAlreadyInstalled = unchecked((int)0x8A15010D);
    private const int InstallDowngrade = unchecked((int)0x8A15010E);
    private const int InstallBlockedByPolicy = unchecked((int)0x8A15010F);
    private const int MsiRebootRequired = 3010;
    /// <summary>APPINSTALLER_CLI_ERROR_INSTALLER_PROHIBITS_ELEVATION: o instalador não roda como administrador (BUG-061).</summary>
    public const int InstallerProhibitsElevation = unchecked((int)0x8A150056);

    public const string MsgNeedsNoAdmin = "Este programa só instala sem administrador, e não foi possível rodar o instalador assim.";

    /// <summary>
    /// Roda o winget SEM administrador e devolve o código de saída, ou null se não deu (trocado nos testes). Usado só
    /// quando o instalador recusa a elevação do app (BUG-061).
    /// </summary>
    public Func<IReadOnlyList<string>, TimeSpan, CancellationToken, Task<int?>> RunUnelevated { get; init; } =
        (args, timeout, ct) => UnelevatedLauncher.RunAndWaitAsync(WingetAliasPath(), args, timeout, ct, m => logger.Warn(m));

    /// <summary>Com o UAC desligado não existe versão sem administrador da conta (trocado nos testes).</summary>
    public Func<bool> HasUnelevatedToken { get; init; } = UnelevatedLauncher.HasUnelevatedToken;

    /// <summary>Atalho do winget que o Instalador de Aplicativo põe na pasta WindowsApps da conta.</summary>
    public static string WingetAliasPath()
    {
        string alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
        return File.Exists(alias) ? alias : "winget.exe";
    }

    /// <summary>
    /// O instalador recusou o administrador do app: roda o mesmo comando sem elevação (mesma conta) e devolve o novo
    /// código. Sem o token sem elevação, ou se não der para iniciar, fica o código original (Classify explica).
    /// </summary>
    private async Task<(int ExitCode, string Output)> RetryWithoutAdminAsync(string id, IReadOnlyList<string> args, int exitCode, string output, CancellationToken ct)
    {
        if (exitCode != InstallerProhibitsElevation) return (exitCode, output);
        if (!HasUnelevatedToken())
        {
            logger.Warn($"winget {id}: o instalador não aceita administrador, e com o UAC desligado não há como rodá-lo sem.");
            return (exitCode, output);
        }
        logger.Info($"winget {id}: o instalador não aceita rodar como administrador; tentando de novo sem administrador.");
        int? again = await RunUnelevated(args, TimeSpan.FromMinutes(30), ct).ConfigureAwait(false);
        if (again is null)
        {
            logger.Warn($"winget {id}: não foi possível rodar o instalador sem administrador.");
            return (exitCode, output);
        }
        return (again.Value, string.Empty);
    }

    public static InstallResult Classify(string id, int exitCode, string output)
    {
        string text = output ?? string.Empty;
        (InstallOutcome outcome, string message) = exitCode switch
        {
            0 when Regex.IsMatch(text, "already installed|j[aá] est[aá] instalad", RegexOptions.IgnoreCase) =>
                (InstallOutcome.AlreadyInstalled, "O programa já estava instalado."),
            0 => (InstallOutcome.Installed, "Instalado com sucesso."),
            PackageAlreadyInstalled or InstallAlreadyInstalled or UpdateNotApplicable =>
                (InstallOutcome.AlreadyInstalled, "O programa já estava instalado (sem atualização disponível)."),
            InstallRebootRequiredToFinish or InstallRebootRequiredToInstall or InstallRebootInitiated or MsiRebootRequired =>
                (InstallOutcome.RebootRequired, "Instalado; reinicie o PC para concluir."),
            NoApplicationsFound => (InstallOutcome.Failed, "Pacote não encontrado no winget."),
            InstallPackageInUse or InstallFileInUse => (InstallOutcome.Failed, "O programa está aberto. Feche-o e tente de novo."),
            InstallInProgress => (InstallOutcome.Failed, "Outra instalação está em andamento. Tente de novo em instantes."),
            InstallMissingDependency => (InstallOutcome.Failed, "Falta uma dependência do programa."),
            InstallDiskFull => (InstallOutcome.Failed, "Espaço em disco insuficiente."),
            InstallInsufficientMemory => (InstallOutcome.Failed, "Memória insuficiente para instalar."),
            InstallNoNetwork => (InstallOutcome.Failed, "Sem conexão com a internet."),
            InstallCancelledByUser => (InstallOutcome.Failed, "Instalação cancelada."),
            InstallDowngrade => (InstallOutcome.AlreadyInstalled, "Uma versão mais nova já está instalada."),
            InstallBlockedByPolicy => (InstallOutcome.Failed, "Bloqueado por política da organização."),
            InstallerProhibitsElevation => (InstallOutcome.Failed, MsgNeedsNoAdmin),
            _ => (InstallOutcome.Failed, $"O instalador terminou com o código 0x{exitCode:X8}.")
        };
        return new InstallResult(id, outcome, exitCode, message);
    }

    public async Task<bool> IsAvailableAsync()
    {
        var r = await shell.RunAsync("winget.exe", ["--version"], TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        return r.Success && r.StdOut.TrimStart().StartsWith('v');
    }

    public async Task<InstallResult> InstallAsync(string id, CancellationToken ct = default)
    {
        if (!CatalogParser.IsValidWingetId(id))
            return new InstallResult(id, InstallOutcome.Failed, -1, "Id de pacote inválido.");

        string[] args =
        [
            "install", "--id", id, "-e", "--silent",
            "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"
        ];
        var r = await shell.RunMutatingAsync($"Instalar {id}", "winget.exe", args, TimeSpan.FromMinutes(30), ct).ConfigureAwait(false);

        if (r.Simulated) return new InstallResult(id, InstallOutcome.Simulated, 0, "Simulado (nada foi instalado).");
        if (r.TimedOut) return new InstallResult(id, InstallOutcome.Failed, -1, "A instalação demorou demais (30 min).");

        var (code, output) = await RetryWithoutAdminAsync(id, args, r.ExitCode, r.StdOut + r.StdErr, ct).ConfigureAwait(false);
        var result = Classify(id, code, output);
        logger.Write(result.Outcome == InstallOutcome.Failed ? LogLevel.Warning : LogLevel.Info, $"winget {id}: {result.OutcomeText}. {result.Message}");
        return result;
    }

    /// <summary>Atualiza só este programa ("winget upgrade --id").</summary>
    public async Task<InstallResult> UpgradeAsync(string id, CancellationToken ct = default)
    {
        if (!CatalogParser.IsValidWingetId(id))
            return new InstallResult(id, InstallOutcome.Failed, -1, "Id de pacote inválido.");

        string[] args =
        [
            "upgrade", "--id", id, "-e", "--silent",
            "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"
        ];
        var r = await shell.RunMutatingAsync($"Atualizar {id}", "winget.exe", args, TimeSpan.FromMinutes(30), ct).ConfigureAwait(false);

        if (r.Simulated) return new InstallResult(id, InstallOutcome.Simulated, 0, "Simulado (nada foi atualizado).");
        if (r.TimedOut) return new InstallResult(id, InstallOutcome.Failed, -1, "A atualização demorou demais (30 min).");

        var (code, output) = await RetryWithoutAdminAsync(id, args, r.ExitCode, r.StdOut + r.StdErr, ct).ConfigureAwait(false);
        var result = ClassifyUpgrade(id, code, output);
        logger.Write(result.Outcome == InstallOutcome.Failed ? LogLevel.Warning : LogLevel.Info, $"winget upgrade {id}: {result.OutcomeText}. {result.Message}");
        return result;
    }

    public static InstallResult ClassifyUpgrade(string id, int exitCode, string output)
    {
        string text = output ?? string.Empty;
        (InstallOutcome outcome, string message) = exitCode switch
        {
            0 when Regex.IsMatch(text, "no (available|applicable) upgrade|no newer package|nenhuma atualiza|nenhum pacote mais recente", RegexOptions.IgnoreCase) =>
                (InstallOutcome.UpToDate, "Já está na versão mais recente."),
            0 => (InstallOutcome.Updated, "Atualizado com sucesso."),
            UpdateNotApplicable or PackageAlreadyInstalled or InstallAlreadyInstalled or InstallDowngrade =>
                (InstallOutcome.UpToDate, "Já está na versão mais recente."),
            InstallRebootRequiredToFinish or InstallRebootRequiredToInstall or InstallRebootInitiated or MsiRebootRequired =>
                (InstallOutcome.RebootRequired, "Atualizado; reinicie o PC para concluir."),
            NoApplicationsFound => (InstallOutcome.Failed, "O winget não encontrou este programa instalado."),
            InstallCancelledByUser => (InstallOutcome.Failed, "Atualização cancelada."),
            // Demais códigos (programa aberto, sem internet, disco cheio...) têm a mesma mensagem da instalação.
            _ when Classify(id, exitCode, text) is { Outcome: InstallOutcome.Failed } failed && !failed.Message.StartsWith("O instalador", StringComparison.Ordinal) =>
                (InstallOutcome.Failed, failed.Message),
            _ => (InstallOutcome.Failed, $"A atualização terminou com o código 0x{exitCode:X8}.")
        };
        return new InstallResult(id, outcome, exitCode, message);
    }

    /// <summary>Resultado do "winget uninstall" para a tela (mensagem clara, como na instalação).</summary>
    public static InstallResult ClassifyUninstall(string id, ShellResult r)
    {
        if (r.Simulated) return new InstallResult(id, InstallOutcome.Simulated, 0, "Simulado (nada foi desinstalado).");
        if (r.TimedOut) return new InstallResult(id, InstallOutcome.Failed, -1, "A desinstalação demorou demais (15 min).");
        (InstallOutcome outcome, string message) = r.ExitCode switch
        {
            0 => (InstallOutcome.Uninstalled, "Desinstalado com sucesso."),
            NoApplicationsFound => (InstallOutcome.Uninstalled, "O programa já não estava instalado."),
            InstallRebootRequiredToFinish or InstallRebootRequiredToInstall or InstallRebootInitiated or MsiRebootRequired =>
                (InstallOutcome.Uninstalled, "Desinstalado; reinicie o PC para concluir."),
            InstallPackageInUse or InstallFileInUse => (InstallOutcome.Failed, "O programa está aberto. Feche-o e tente de novo."),
            InstallInProgress => (InstallOutcome.Failed, "Outra instalação está em andamento. Tente de novo em instantes."),
            InstallCancelledByUser => (InstallOutcome.Failed, "Desinstalação cancelada."),
            InstallBlockedByPolicy => (InstallOutcome.Failed, "Bloqueado por política da organização."),
            _ => (InstallOutcome.Failed, $"O desinstalador terminou com o código 0x{r.ExitCode:X8}.")
        };
        return new InstallResult(id, outcome, r.ExitCode, message);
    }

    public async Task<ShellResult> UninstallAsync(string id, CancellationToken ct = default)
    {
        if (!CatalogParser.IsValidWingetId(id))
            return new ShellResult(-1, string.Empty, "Id de pacote inválido.", false);
        var r = await shell.RunMutatingAsync($"Desinstalar {id}", "winget.exe",
        [
            "uninstall", "--id", id, "-e", "--silent", "--accept-source-agreements", "--disable-interactivity"
        ], TimeSpan.FromMinutes(15), ct).ConfigureAwait(false);
        logger.Write(r.Success ? LogLevel.Info : LogLevel.Warning, $"winget uninstall {id}: código {r.ExitCode}.");
        return r;
    }

    /// <summary>
    /// Ids do winget já instalados. Usa o "winget export" (JSON, igual em qualquer idioma do Windows) em vez da tabela do
    /// "winget list", que corta os ids longos com "…". Só lê: o arquivo exportado vai para uma pasta temporária própria e é apagado.
    /// Null quando o winget não respondeu (a tela diz que não conseguiu verificar, em vez de marcar tudo como não instalado).
    /// </summary>
    public async Task<IReadOnlySet<string>?> ListInstalledIdsAsync(CancellationToken ct = default)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"gueibs-winget-{Guid.NewGuid():N}");
        string file = Path.Combine(dir, "instalados.json");
        try
        {
            Directory.CreateDirectory(dir);
            var r = await shell.RunAsync("winget.exe",
                ["export", "-o", file, "--source", "winget", "--accept-source-agreements", "--disable-interactivity"],
                TimeSpan.FromMinutes(3), new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
            if (!File.Exists(file))
            {
                logger.Warn($"winget export não gerou a lista de instalados (código {r.ExitCode}).");
                return null;
            }
            var ids = ParseExport(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false));
            if (ids is null) logger.Warn("winget export: arquivo em formato inesperado.");
            return ids;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.Warn($"Não foi possível ler os programas instalados: {ex.Message}");
            return null;
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Lê os PackageIdentifier do JSON do "winget export". Null se o formato não for o esperado.</summary>
    public static IReadOnlySet<string>? ParseExport(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("Sources", out var sources) || sources.ValueKind != System.Text.Json.JsonValueKind.Array) return null;
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in sources.EnumerateArray())
            {
                if (!source.TryGetProperty("Packages", out var packages) || packages.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                foreach (var p in packages.EnumerateArray())
                    if (p.TryGetProperty("PackageIdentifier", out var id) && id.GetString() is { } s && CatalogParser.IsValidWingetId(s))
                        ids.Add(s);
            }
            return ids;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<UpgradeCandidate>> ListUpgradesAsync()
    {
        var r = await shell.RunAsync("winget.exe",
            ["upgrade", "--accept-source-agreements", "--disable-interactivity"],
            TimeSpan.FromMinutes(2), new System.Text.UTF8Encoding(false)).ConfigureAwait(false);
        return ParseUpgradeTable(r.StdOut);
    }

    public async Task<ShellResult> UpgradeAllAsync(CancellationToken ct = default)
    {
        var r = await shell.RunMutatingAsync("Atualizar todos os programas", "winget.exe",
        [
            "upgrade", "--all", "--silent",
            "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"
        ], TimeSpan.FromMinutes(90), ct).ConfigureAwait(false);
        logger.Info(r.Simulated ? "Atualização simulada." : $"winget upgrade --all terminou com código {r.ExitCode}.");
        return r;
    }

    /// <summary>
    /// Lê a tabela do "winget upgrade" (cabeçalho localizado): as colunas são localizadas pelas posições
    /// dos títulos na linha acima do separador "----".
    /// </summary>
    public static IReadOnlyList<UpgradeCandidate> ParseUpgradeTable(string output)
    {
        var lines = output.Replace("\r", "\n").Split('\n')
            .Select(l => l.TrimEnd())
            .Where(l => l.Length > 0)
            .ToList();
        int sep = lines.FindIndex(l => l.StartsWith("---", StringComparison.Ordinal));
        if (sep <= 0) return [];

        var header = lines[sep - 1];
        var starts = Regex.Matches(header, @"\S+").Select(m => m.Index).ToList();
        if (starts.Count < 4) return [];

        var result = new List<UpgradeCandidate>();
        foreach (var line in lines.Skip(sep + 1))
        {
            if (line.Length <= starts[3]) continue; // rodapé ("x atualizações disponíveis")
            string Col(int i) => i + 1 < starts.Count
                ? Slice(line, starts[i], starts[i + 1])
                : Slice(line, starts[i], line.Length);
            var id = Col(1);
            if (!CatalogParser.IsValidWingetId(id)) continue;
            result.Add(new UpgradeCandidate(Col(0), id, Col(2), Col(3)));
        }
        return result;
    }

    private static string Slice(string s, int from, int to) =>
        from >= s.Length ? string.Empty : s[from..Math.Min(to, s.Length)].Trim();
}
