using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using GueibsOptimizer.Core;
using GueibsOptimizer.Models;

namespace GueibsOptimizer.Services;

public sealed record FixStepResult(string Display, bool Success, string Output);

/// <summary>Uma correção avulsa: comandos exatos (fixos), risco e se pede reinício.</summary>
public sealed record FixAction(string Key, string Title, string Description, TweakRisk Risk, bool NeedsReboot, IReadOnlyList<string> Commands);

/// <summary>
/// 9.6: correções com comando visível antes de executar, cancelamento entre etapas e resumo da saída.
/// O reset do Windows Update renomeia as pastas (nunca apaga) e sempre religa os serviços (try/finally).
/// </summary>
public sealed class FixesService(TweakContext ctx)
{
    public static readonly string[] UpdateServices = ["wuauserv", "bits", "cryptsvc", "msiserver"];

    public static string WindowsDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public static string ExplorerCacheDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Explorer");

    public static readonly IReadOnlyList<(string File, string[] Args)> NetworkReset =
    [
        ("netsh.exe", ["winsock", "reset"]),
        ("netsh.exe", ["int", "ip", "reset"]),
        ("ipconfig.exe", ["/flushdns"]),
        ("ipconfig.exe", ["/release"]),
        ("ipconfig.exe", ["/renew"])
    ];

    public static readonly IReadOnlyList<(string File, string[] Args)> RenewIp =
    [
        ("ipconfig.exe", ["/release"]),
        ("ipconfig.exe", ["/renew"])
    ];

    /// <summary>Fila de impressão do Windows: os trabalhos parados ficam aqui enquanto o Spooler está desligado.</summary>
    public static string SpoolDir => Path.Combine(WindowsDir, "System32", "spool", "PRINTERS");

    public const string VideoDriverShortcut = "Win+Ctrl+Shift+B";

    /// <summary>13.8: MRT em verificação rápida, silenciosa e só de detecção (/N: não remove nada).</summary>
    public static readonly string[] MrtArgs = ["/Q", "/N"];
    public static string MrtDisplay => Display("mrt.exe", MrtArgs);
    public static string MrtPath => Path.Combine(WindowsDir, "System32", "MRT.exe");
    public static string MrtLog => Path.Combine(WindowsDir, "debug", "mrt.log");

    /// <summary>Correções que derrubam a conexão: recusadas numa sessão de Área de Trabalho Remota (13.8).</summary>
    public static readonly IReadOnlySet<string> DropsConnection = new HashSet<string> { "network", "ip-renew" };

    public static string Display(string file, IEnumerable<string> args) => $"{Path.GetFileNameWithoutExtension(file)} {string.Join(" ", args)}";

    /// <summary>Nome do backup renomeado, com data, ex.: SoftwareDistribution.bak-20261119-0130.</summary>
    public static string BackupName(string folder, DateTime when) => $"{folder}.bak-{when:yyyyMMdd-HHmm}";

    /// <summary>16.7: sincroniza a hora com o servidor já configurado (não troca o servidor).</summary>
    public static readonly string[] TimeSyncArgs = ["/resync"];
    public static readonly IReadOnlyList<(string File, string[] Args)> WingetRepair =
    [
        ("winget.exe", ["source", "reset", "--force"]),
        ("winget.exe", ["source", "update"])
    ];

    /// <summary>Erro do w32tm quando o serviço Horário do Windows está parado.</summary>
    public const string TimeServiceStopped = "0x80070426";

    public static IReadOnlyList<FixAction> Actions { get; } =
    [
        new("network", "Resetar a rede", "Reinicia a pilha de rede do Windows (Winsock e TCP/IP), limpa o cache de DNS e renova o endereço IP. Use quando a internet some, cai sozinha ou só alguns sites não abrem.",
            TweakRisk.Medium, true, NetworkReset.Select(c => Display(c.File, c.Args)).ToList()),
        new("windows-update", "Resetar componentes do Windows Update", "Para os serviços do Windows Update, renomeia SoftwareDistribution e catroot2 (cópias de segurança, nada é apagado) e liga os serviços de novo. Use quando as atualizações travam ou dão erro sempre.",
            TweakRisk.Medium, true,
            [.. UpdateServices.Select(s => $"net stop {s}"), @"ren %WINDIR%\SoftwareDistribution SoftwareDistribution.bak-YYYYMMDD-HHMM", @"ren %WINDIR%\System32\catroot2 catroot2.bak-YYYYMMDD-HHMM", .. UpdateServices.Select(s => $"net start {s}")]),
        new("store-cache", "Limpar o cache da Microsoft Store", "Executa a ferramenta oficial wsreset, que limpa o cache da Store e a abre em seguida. Use quando downloads ou atualizações da Store não andam.",
            TweakRisk.Low, false, ["wsreset"]),
        new("icon-cache", "Reconstruir cache de ícones e miniaturas", "Fecha o Explorer, apaga os arquivos de cache iconcache*.db e thumbcache*.db do seu perfil (o Windows os recria) e abre o Explorer de novo. Use quando ícones aparecem errados ou em branco.",
            TweakRisk.Low, false, ["taskkill /f /im explorer.exe", @"del %LOCALAPPDATA%\Microsoft\Windows\Explorer\iconcache*.db", @"del %LOCALAPPDATA%\Microsoft\Windows\Explorer\thumbcache*.db", "explorer"]),
        new("dns-flush", "Limpar o cache de DNS", "Apaga os endereços de sites guardados pelo Windows, que são buscados de novo na próxima visita. Use quando um site mudou de servidor ou não abre só no seu PC.",
            TweakRisk.Low, false, ["ipconfig /flushdns"]),
        new("ip-renew", "Renovar o endereço IP", "Devolve o endereço IP ao roteador e pede um novo. A internet cai por alguns segundos, e acesso remoto ou chamadas em andamento desconectam. Use quando aparece \"sem internet\" com o Wi-Fi ou o cabo conectados.",
            TweakRisk.Low, false, RenewIp.Select(c => Display(c.File, c.Args)).ToList()),
        new("printer", "Destravar a impressora", "Para o serviço de impressão (Spooler), apaga os trabalhos travados na fila e liga o serviço de novo. Os documentos que estavam na fila são cancelados e precisam ser enviados de novo.",
            TweakRisk.Low, false, ["net stop Spooler", @"del %WINDIR%\System32\spool\PRINTERS\*", "net start Spooler"]),
        new("audio", "Reiniciar o áudio", "Reinicia os serviços de áudio do Windows (AudioEndpointBuilder e Audiosrv). O som para por alguns segundos. Use quando o som some, trava ou o dispositivo não aparece.",
            TweakRisk.Low, false, ["net stop AudioEndpointBuilder /y", "net start AudioEndpointBuilder", "net start Audiosrv"]),
        new("bluetooth", "Reiniciar o Bluetooth", "Reinicia o serviço de suporte do Bluetooth (bthserv). Os dispositivos Bluetooth desconectam e reconectam sozinhos. Use quando fone, controle ou mouse Bluetooth não conectam.",
            TweakRisk.Low, false, ["net stop bthserv", "net start bthserv"]),
        new("explorer", "Reiniciar o Explorer", "Fecha e abre de novo o Explorador do Windows (barra de tarefas, área de trabalho e pastas). As janelas de pastas abertas fecham. Use quando a barra de tarefas ou o Menu Iniciar travam.",
            TweakRisk.Low, false, ["taskkill /f /im explorer.exe", "explorer"]),
        new("video-driver", "Reiniciar o driver de vídeo", "Envia o atalho do próprio Windows Win+Ctrl+Shift+B: a tela pisca preta por um segundo e o driver de vídeo é reiniciado. Os programas abertos continuam. Use quando a imagem trava, fica preta ou com defeito.",
            TweakRisk.Low, false, [VideoDriverShortcut]),
        new("mrt", "Verificar com a Ferramenta de Remoção de Software Mal-Intencionado", "Roda a verificação rápida da ferramenta oficial da Microsoft (MRT), que o Windows Update entrega todo mês, só no modo de detecção: ela não apaga nada. O resultado fica no relatório %WINDIR%\\debug\\mrt.log, mostrado no fim. Não substitui o antivírus. Pode levar alguns minutos.",
            TweakRisk.Low, false, [MrtDisplay]),
        new("time-sync", "Sincronizar o relógio agora", "Pede ao Windows para acertar a hora agora com o servidor de hora já configurado (w32tm). Se o serviço Horário do Windows estiver parado, ele é iniciado só desta vez. Não troca o servidor nem o fuso. Use quando a hora está errada, o que quebra logins, lojas de jogos e sites seguros.",
            TweakRisk.Low, false, [Display("w32tm.exe", TimeSyncArgs)]),
        new("winget-repair", "Reparar o winget", "Volta as fontes do winget (o instalador de programas do Windows) ao padrão oficial e baixa a lista de novo. Use quando a aba Instalar Apps não encontra nada ou dá erro de fonte. Se o winget não estiver instalado, o resumo indica o Instalador de Aplicativo na Microsoft Store.",
            TweakRisk.Low, false, WingetRepair.Select(c => Display(c.File, c.Args)).ToList())
    ];

    public async Task<IReadOnlyList<FixStepResult>> RunAsync(FixAction action, IProgress<string>? progress, CancellationToken ct) => action.Key switch
    {
        "network" => await RunCommandsAsync(NetworkReset, progress, ct).ConfigureAwait(false),
        "windows-update" => await ResetWindowsUpdateAsync(progress, ct).ConfigureAwait(false),
        "store-cache" => await RunCommandsAsync([("wsreset.exe", [])], progress, ct).ConfigureAwait(false),
        "icon-cache" => await RebuildIconCacheAsync(progress, ct).ConfigureAwait(false),
        "dns-flush" => await RunCommandsAsync([("ipconfig.exe", ["/flushdns"])], progress, ct).ConfigureAwait(false),
        "ip-renew" => await RunCommandsAsync(RenewIp, progress, ct).ConfigureAwait(false),
        "printer" => await RestartServicesAsync(["Spooler"], ClearPrintQueue, progress, ct).ConfigureAwait(false),
        "audio" => await RestartAudioAsync(progress, ct).ConfigureAwait(false),
        "bluetooth" => await RestartServicesAsync(["bthserv"], null, progress, ct).ConfigureAwait(false),
        "explorer" => await RestartExplorerAsync(progress, ct).ConfigureAwait(false),
        "video-driver" => [ResetVideoDriver(progress)],
        "mrt" => await RunMrtAsync(progress, ct).ConfigureAwait(false),
        "time-sync" => await SyncTimeAsync(progress, ct).ConfigureAwait(false),
        "winget-repair" => await RepairWingetAsync(progress, ct).ConfigureAwait(false),
        _ => [new FixStepResult(action.Key, false, "Correção desconhecida.")]
    };

    private async Task<List<FixStepResult>> RunCommandsAsync(IEnumerable<(string File, string[] Args)> commands, IProgress<string>? progress, CancellationToken ct)
    {
        var results = new List<FixStepResult>();
        foreach (var (file, args) in commands)
        {
            ct.ThrowIfCancellationRequested();
            string display = Display(file, args);
            progress?.Report($"> {display}");
            var r = await ctx.Shell.RunMutatingAsync(display, file, args, TimeSpan.FromMinutes(3), ct).ConfigureAwait(false);
            var output = r.Simulated ? "[simulação]" : Summarize(r.StdOut + "\n" + r.StdErr);
            if (output.Length > 0) progress?.Report(output);
            results.Add(new FixStepResult(display, r.Success, output));
        }
        return results;
    }

    private async Task<List<FixStepResult>> SyncTimeAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var results = await RunCommandsAsync([("w32tm.exe", TimeSyncArgs)], progress, ct).ConfigureAwait(false);
        if (results[0].Success || !results[0].Output.Contains(TimeServiceStopped, StringComparison.OrdinalIgnoreCase)) return results;
        progress?.Report("O serviço Horário do Windows estava parado: iniciando só desta vez.");
        results.AddRange(await RunCommandsAsync([("net.exe", ["start", "w32time"]), ("w32tm.exe", TimeSyncArgs)], progress, ct).ConfigureAwait(false));
        return results;
    }

    private async Task<List<FixStepResult>> RepairWingetAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var results = await RunCommandsAsync(WingetRepair, progress, ct).ConfigureAwait(false);
        if (!ctx.DryRun && results.All(r => !r.Success))
        {
            const string hint = "O winget não respondeu. Se ele não estiver instalado, instale o \"Instalador de Aplicativo\" pela Microsoft Store.";
            progress?.Report(hint);
            results.Add(new FixStepResult("winget", false, hint));
        }
        return results;
    }

    private async Task<List<FixStepResult>> RunMrtAsync(IProgress<string>? progress, CancellationToken ct)
    {
        if (!ctx.DryRun && !File.Exists(MrtPath))
            return [new FixStepResult(MrtDisplay, false, "A ferramenta MRT não está neste PC. Ela chega pelo Windows Update.")];
        progress?.Report($"> {MrtDisplay}");
        var r = await ctx.Shell.RunMutatingAsync(MrtDisplay, MrtPath, MrtArgs, TimeSpan.FromMinutes(30), ct).ConfigureAwait(false);
        if (r.Simulated) return [new FixStepResult(MrtDisplay, true, "[simulação]")];
        string log = string.Empty;
        try { if (File.Exists(MrtLog)) log = Summarize(File.ReadAllText(MrtLog), 6); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        if (log.Length > 0) progress?.Report(log);
        return [new FixStepResult(MrtDisplay, r.Success, log)];
    }

    /// <summary>Últimas linhas não vazias da saída (o resumo mostrado na tela).</summary>
    public static string Summarize(string output, int lines = 4) =>
        string.Join(Environment.NewLine, output.Replace("\r", string.Empty).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(lines));

    private async Task<List<FixStepResult>> ResetWindowsUpdateAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var results = new List<FixStepResult>();
        try
        {
            results.AddRange(await RunCommandsAsync(UpdateServices.Select(s => ("net.exe", new[] { "stop", s })), progress, ct).ConfigureAwait(false));
            foreach (var folder in new[] { Path.Combine(WindowsDir, "SoftwareDistribution"), Path.Combine(WindowsDir, "System32", "catroot2") })
            {
                ct.ThrowIfCancellationRequested();
                string target = Path.Combine(Path.GetDirectoryName(folder)!, BackupName(Path.GetFileName(folder), DateTime.Now));
                string display = $"ren {folder} {Path.GetFileName(target)}";
                progress?.Report($"> {display}");
                if (ctx.DryRun)
                {
                    ctx.Logger.Simulated(display);
                    results.Add(new FixStepResult(display, true, "[simulação]"));
                    continue;
                }
                try
                {
                    if (Directory.Exists(folder)) Directory.Move(folder, target);
                    ctx.Logger.Info($"Windows Update: {folder} renomeada para {target}.");
                    results.Add(new FixStepResult(display, true, "renomeada"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    results.Add(new FixStepResult(display, false, ex.Message));
                    progress?.Report(ex.Message);
                }
            }
        }
        finally
        {
            // Sempre religa os serviços, mesmo após cancelamento ou erro.
            results.AddRange(await RunCommandsAsync(UpdateServices.Reverse().Select(s => ("net.exe", new[] { "start", s })), progress, CancellationToken.None).ConfigureAwait(false));
        }
        return results;
    }

    private async Task<List<FixStepResult>> RebuildIconCacheAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var results = new List<FixStepResult>();
        int[] killed = ExplorerPids();
        try
        {
            results.AddRange(await RunCommandsAsync([("taskkill.exe", ["/f", "/im", "explorer.exe"])], progress, ct).ConfigureAwait(false));
            await Task.Delay(1000, ct).ConfigureAwait(false);
            int deleted = 0, skipped = 0;
            foreach (var pattern in new[] { "iconcache*.db", "thumbcache*.db" })
            {
                if (!Directory.Exists(ExplorerCacheDir)) break;
                foreach (var file in Directory.EnumerateFiles(ExplorerCacheDir, pattern))
                {
                    if (ctx.DryRun) { ctx.Logger.Simulated($"Apagar {file}"); deleted++; continue; }
                    try { File.Delete(file); deleted++; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
                }
            }
            string summary = $"{deleted} arquivo(s) de cache apagados, {skipped} em uso ignorados.";
            progress?.Report(summary);
            results.Add(new FixStepResult("del iconcache*.db / thumbcache*.db", true, summary));
        }
        finally
        {
            results.Add(await StartExplorerAsync(killed).ConfigureAwait(false));
        }
        return results;
    }

    /// <summary>PIDs do Explorer abertos agora (trocado nos testes).</summary>
    public Func<int[]> ExplorerPids { get; init; } = () =>
    {
        var list = Process.GetProcessesByName("explorer");
        try { return list.Select(p => p.Id).ToArray(); }
        finally { foreach (var p in list) p.Dispose(); }
    };

    /// <summary>Abre o Explorer sem administrador; devolve se conseguiu (trocado nos testes).</summary>
    public Func<string, bool> StartUnelevated { get; init; } = path => UnelevatedLauncher.Start(path, m => ctx.Logger.Warn(m)) is not null;

    /// <summary>
    /// O app roda elevado com o UAC ligado, ou seja, existe uma versão sem administrador da mesma conta (trocado nos testes).
    /// Com o UAC desligado tudo roda como administrador, o Explorer de sempre também, e abrir direto é o normal.
    /// </summary>
    public Func<bool> HasUnelevatedToken { get; init; } = UnelevatedLauncher.HasUnelevatedToken;

    /// <summary>Abre o Explorer direto, com o token do app (trocado nos testes).</summary>
    public Action<string> StartDirect { get; init; } = path => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();

    /// <summary>Espera entre as conferências (trocado nos testes).</summary>
    public Func<TimeSpan, Task> Delay { get; init; } = Task.Delay;

    /// <summary>Quanto tempo esperar o próprio Windows reabrir o Explorer depois do taskkill.</summary>
    public static readonly TimeSpan ShellRestartWait = TimeSpan.FromSeconds(10);

    public static string ExplorerPath => Path.Combine(WindowsDir, "explorer.exe");

    /// <summary>
    /// Reabre o Explorer depois do taskkill SEM herdar o administrador do app (BUG-044): primeiro espera o Windows
    /// reabri-lo sozinho (ele faz isso quando o Explorer é encerrado à força), depois abre com o token de um processo
    /// sem elevação da mesma pessoa. Só se os dois falharem abre com a elevação, e avisa. Com o UAC desligado não existe
    /// versão sem administrador: abre direto, como o Windows faria.
    /// </summary>
    private async Task<FixStepResult> StartExplorerAsync(int[] killed)
    {
        if (ctx.DryRun)
        {
            ctx.Logger.Simulated("Abrir o Explorer");
            return new FixStepResult("explorer", true, "[simulação]");
        }
        var step = TimeSpan.FromMilliseconds(500);
        for (var waited = TimeSpan.Zero; waited < ShellRestartWait; waited += step)
        {
            if (ExplorerPids().Except(killed).Any())
            {
                ctx.Logger.Info("Explorer reaberto pelo Windows.");
                return new FixStepResult("explorer", true, "Explorer reaberto pelo Windows.");
            }
            await Delay(step).ConfigureAwait(false);
        }
        try
        {
            if (!HasUnelevatedToken())
            {
                StartDirect(ExplorerPath);
                ctx.Logger.Info("Explorer aberto (UAC desligado: a conta já roda como administrador).");
                return new FixStepResult("explorer", true, "Explorer aberto.");
            }
            if (StartUnelevated(ExplorerPath))
            {
                ctx.Logger.Info("Explorer aberto sem administrador.");
                return new FixStepResult("explorer", true, "Explorer aberto.");
            }
            StartDirect(ExplorerPath);
            const string warning = "O Explorer foi aberto como administrador porque o Windows não o reabriu. Saia e entre de novo na sua conta para voltar ao normal.";
            ctx.Logger.Warn(warning);
            return new FixStepResult("explorer", false, warning);
        }
        catch (Exception ex)
        {
            ctx.Logger.Error("Não foi possível reabrir o Explorer", ex);
            return new FixStepResult("explorer", false, ex.Message);
        }
    }

    private async Task<List<FixStepResult>> RestartExplorerAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var results = new List<FixStepResult>();
        int[] killed = ExplorerPids();
        try
        {
            results.AddRange(await RunCommandsAsync([("taskkill.exe", ["/f", "/im", "explorer.exe"])], progress, ct).ConfigureAwait(false));
        }
        finally
        {
            progress?.Report("> explorer");
            results.Add(await StartExplorerAsync(killed).ConfigureAwait(false));
        }
        return results;
    }

    /// <summary>
    /// Para os serviços, roda a etapa do meio (se houver) e sempre liga os serviços de novo, na ordem inversa,
    /// mesmo com cancelamento ou erro (como no reset do Windows Update).
    /// </summary>
    private async Task<List<FixStepResult>> RestartServicesAsync(IReadOnlyList<string> services, Func<IProgress<string>?, FixStepResult>? middle,
        IProgress<string>? progress, CancellationToken ct)
    {
        var results = new List<FixStepResult>();
        try
        {
            results.AddRange(await RunCommandsAsync(services.Select(s => ("net.exe", new[] { "stop", s })), progress, ct).ConfigureAwait(false));
            ct.ThrowIfCancellationRequested();
            if (middle is not null) results.Add(middle(progress));
        }
        finally
        {
            results.AddRange(await RunCommandsAsync(services.Reverse().Select(s => ("net.exe", new[] { "start", s })), progress, CancellationToken.None).ConfigureAwait(false));
        }
        return results;
    }

    /// <summary>AudioEndpointBuilder parado com /y leva junto o Audiosrv, que depende dele; os dois sempre voltam, mesmo se cancelar.</summary>
    private async Task<List<FixStepResult>> RestartAudioAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var results = new List<FixStepResult>();
        try
        {
            results.AddRange(await RunCommandsAsync([("net.exe", ["stop", "AudioEndpointBuilder", "/y"])], progress, ct).ConfigureAwait(false));
        }
        finally
        {
            results.AddRange(await RunCommandsAsync([("net.exe", ["start", "AudioEndpointBuilder"]), ("net.exe", ["start", "Audiosrv"])],
                progress, CancellationToken.None).ConfigureAwait(false));
        }
        return results;
    }

    /// <summary>
    /// Arquivos da fila de impressão; vazio se a pasta não existe (trocado nos testes, que nunca leem a pasta real: BUG-060).
    /// Lança se o Windows negar a leitura (sem administrador).
    /// </summary>
    public Func<IReadOnlyList<string>> ListSpoolFiles { get; init; } = () =>
        Directory.Exists(SpoolDir) ? Directory.EnumerateFiles(SpoolDir).ToList() : [];

    public const string SpoolUnreadable = "Não foi possível ler a fila de impressão: {0}";
    public const string SpoolUnreadableSimulated = "Simulação: a fila de impressão seria limpa, mas não foi possível lê-la agora: {0}";

    /// <summary>Apaga só os arquivos da fila de impressão (spool\PRINTERS), com o Spooler parado.</summary>
    private FixStepResult ClearPrintQueue(IProgress<string>? progress)
    {
        string display = $@"del {SpoolDir}\*";
        progress?.Report($"> {display}");

        // Pasta que não dá para ler (sem administrador) vira um passo com falha explicada, nunca uma exceção que
        // derruba a correção inteira; o Spooler é ligado de novo do mesmo jeito (BUG-060).
        IReadOnlyList<string> files;
        try { files = ListSpoolFiles(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            string failure = string.Format(CultureInfo.InvariantCulture, ctx.DryRun ? SpoolUnreadableSimulated : SpoolUnreadable, ex.Message);
            progress?.Report(failure);
            ctx.Logger.Warn(failure);
            return new FixStepResult(display, false, failure);
        }

        int deleted = 0, skipped = 0;
        foreach (var file in files)
        {
            if (ctx.DryRun) { ctx.Logger.Simulated($"Apagar {file}"); deleted++; continue; }
            try { File.Delete(file); deleted++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
        }
        string summary = ctx.DryRun
            ? $"Simulação: {deleted} arquivo(s) da fila de impressão seriam apagados."
            : $"{deleted} arquivo(s) da fila de impressão apagados, {skipped} em uso ignorados.";
        progress?.Report(summary);
        ctx.Logger.Info(summary);
        return new FixStepResult(display, skipped == 0, summary);
    }

    /// <summary>Win+Ctrl+Shift+B: atalho do próprio Windows que reinicia o driver de vídeo (os programas continuam abertos).</summary>
    private FixStepResult ResetVideoDriver(IProgress<string>? progress)
    {
        string display = VideoDriverShortcut;
        progress?.Report($"> {display}");
        if (ctx.DryRun)
        {
            ctx.Logger.Simulated($"Enviar o atalho {VideoDriverShortcut}");
            return new FixStepResult(display, true, "[simulação]");
        }
        var inputs = VideoDriverInputs();
        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        bool ok = sent == inputs.Length;
        string message = ok ? "Atalho enviado: a tela pisca e o driver de vídeo é reiniciado." : "O Windows não aceitou o atalho de teclado.";
        if (ok) ctx.Logger.Info($"Reiniciar o driver de vídeo: {message}");
        else ctx.Logger.Warn($"Reiniciar o driver de vídeo: {message}");
        progress?.Report(message);
        return new FixStepResult(display, ok, message);
    }

    private const ushort VkLwin = 0x5B, VkControl = 0x11, VkShift = 0x10, VkB = 0x42;
    private const uint InputKeyboard = 1, KeyEventExtended = 0x0001, KeyEventKeyUp = 0x0002;

    /// <summary>Teclas do atalho: aperta Win, Ctrl, Shift e B nessa ordem e solta na ordem inversa.</summary>
    internal static Input[] VideoDriverInputs()
    {
        ushort[] keys = [VkLwin, VkControl, VkShift, VkB];
        return [.. keys.Select(k => KeyInput(k, up: false)), .. keys.Reverse().Select(k => KeyInput(k, up: true))];
    }

    internal static (ushort Key, bool Up) Describe(Input input) => (input.u.ki.wVk, (input.u.ki.dwFlags & KeyEventKeyUp) != 0);

    private static Input KeyInput(ushort vk, bool up) => new()
    {
        type = InputKeyboard,
        u = new InputUnion { ki = new KeybdInput { wVk = vk, dwFlags = (up ? KeyEventKeyUp : 0) | (vk == VkLwin ? KeyEventExtended : 0) } }
    };

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input
    {
        public uint type;
        public InputUnion u;
    }

    // O union tem o tamanho do maior membro (MOUSEINPUT): sem ele o SendInput recusa o cbSize.
    [StructLayout(LayoutKind.Explicit)]
    internal struct InputUnion
    {
        [FieldOffset(0)] public MouseInput mi;
        [FieldOffset(0)] public KeybdInput ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeybdInput
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);

    /// <summary>Resumo final: quantas etapas deram certo e se precisa reiniciar.</summary>
    public static string FinalSummary(FixAction action, IReadOnlyList<FixStepResult> results, bool cancelled)
    {
        int ok = results.Count(r => r.Success);
        string text = cancelled ? $"Cancelado: {ok} de {results.Count} etapa(s) concluídas." : $"{ok} de {results.Count} etapa(s) concluídas.";
        if (!cancelled && action.NeedsReboot && ok > 0) text += " Reinicie o PC para concluir.";
        return text;
    }
    /// <summary>Seção do --report: o que cada correção executaria (nada é executado).</summary>
    public static Task WriteReportAsync(System.IO.StringWriter w)
    {
        w.WriteLine();
        w.WriteLine("== Correções (executariam, sob confirmação) ==");
        foreach (var a in Actions)
        {
            w.WriteLine($"{a.Title} (risco {TweakText.RiskText(a.Risk)}{(a.NeedsReboot ? ", pede reinício" : string.Empty)}):");
            foreach (var c in a.Commands) w.WriteLine($"  - {c}");
        }
        return Task.CompletedTask;
    }
}