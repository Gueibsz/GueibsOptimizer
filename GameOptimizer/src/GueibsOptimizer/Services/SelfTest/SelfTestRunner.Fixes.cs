using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services.SelfTest;

/// <summary>
/// Suíte fixes: roda de verdade as correções rápidas que não derrubam a conexão (DNS, impressora, áudio, Bluetooth,
/// Explorer, driver de vídeo) e a limpeza do cache de navegadores fechados. Renovar o IP só em simulação: derruba o
/// acesso remoto. Antes e depois de cada teste lê o estado dos serviços; depois de cada um, ping em 1.1.1.1 (sem
/// resposta, a suíte para). Pré-condição não atendida (serviço parado, fila de impressão com documentos, navegador
/// sem cache) vira Pulado: o autoteste nunca liga um serviço que estava parado nem cancela impressões de verdade.
/// </summary>
public sealed partial class SelfTestRunner
{
    /// <summary>Correções que o autoteste roda só em simulação (derrubam a rede ou o acesso remoto).</summary>
    public static readonly HashSet<string> FixesDryRunOnly = new(StringComparer.OrdinalIgnoreCase) { "ip-renew", "network", "windows-update" };

    /// <summary>Serviços que cada correção reinicia (o resto do sistema não pode mudar de estado por causa dela).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> FixServices = new Dictionary<string, string[]>
    {
        ["printer"] = ["Spooler"],
        ["audio"] = ["AudioEndpointBuilder", "Audiosrv"],
        ["bluetooth"] = ["bthserv"],
        ["dns-flush"] = [],
        ["explorer"] = [],
        ["video-driver"] = []
    };

    private bool _fixesStop;

    private async Task FixesSuiteAsync()
    {
        var real = new FixesService(_ctx);

        await RunFixAsync(real, "dns-flush", r =>
        {
            // Depois de limpar o cache, o nome precisa resolver de novo (pergunta ao DNS de verdade).
            try { r.Evidence["resolve_github.com"] = Dns.GetHostAddresses("github.com").Length > 0 ? "ok" : "sem endereço"; }
            catch (Exception ex) { r.Fail($"Depois de limpar o DNS, github.com não resolveu: {ex.Message}"); }
            return Task.CompletedTask;
        }).ConfigureAwait(false);

        await RunFixAsync(real, "printer", null, precondition: r =>
        {
            int queued = Directory.Exists(FixesService.SpoolDir) ? Directory.EnumerateFiles(FixesService.SpoolDir).Count() : 0;
            r.Evidence["fila_de_impressao_antes"] = queued;
            return queued == 0 ? null : $"Há {queued} arquivo(s) na fila de impressão: o autoteste não cancela impressões de verdade.";
        }).ConfigureAwait(false);

        await RunFixAsync(real, "audio", null).ConfigureAwait(false);
        await RunFixAsync(real, "bluetooth", null).ConfigureAwait(false);

        int[] explorerBefore = [];
        List<bool?> elevatedBefore = [];
        await RunFixAsync(real, "explorer", async r =>
        {
            int[] after = [];
            for (int i = 0; i < 20 && after.Length == 0; i++)
            {
                after = ExplorerPids();
                if (after.Length == 0) await Task.Delay(500).ConfigureAwait(false);
            }
            r.Evidence["explorer_pids_antes"] = string.Join(",", explorerBefore);
            r.Evidence["explorer_pids_depois"] = string.Join(",", after);
            if (after.Length == 0) { r.Fail("O Explorer não voltou depois de reiniciar."); return; }
            if (after.SequenceEqual(explorerBefore)) r.Fail("O Explorer não foi reiniciado (mesmos processos de antes).");
            // O app roda como administrador: o Explorer reaberto não pode herdar a elevação (BUG-044). Com o UAC
            // desligado o Explorer de antes já era elevado; vale "igual a antes".
            var elevated = after.Select(UnelevatedLauncher.IsElevated).ToList();
            r.Evidence["explorer_elevado_antes"] = string.Join(",", elevatedBefore.Select(e => e?.ToString() ?? "?"));
            r.Evidence["explorer_elevado_depois"] = string.Join(",", elevated.Select(e => e?.ToString() ?? "?"));
            r.Evidence["uac_com_versao_sem_admin"] = UnelevatedLauncher.HasUnelevatedToken();
            if (elevated.Any(e => e == true) && !elevatedBefore.Any(e => e == true))
                r.Fail("O Explorer reaberto está rodando como administrador, e o de antes não estava.");
        }, precondition: r =>
        {
            explorerBefore = ExplorerPids();
            elevatedBefore = explorerBefore.Select(UnelevatedLauncher.IsElevated).ToList();
            return explorerBefore.Length == 0 ? "O Explorer não estava aberto." : null;
        }).ConfigureAwait(false);

        await RunFixAsync(real, "video-driver", r =>
        {
            r.Note("O atalho foi aceito pelo Windows; a piscada da tela só a pessoa vê.");
            return Task.CompletedTask;
        }).ConfigureAwait(false);

        // Renovar o IP: só simulação, e o endereço não pode mudar.
        await Test("fixes.ip-renew", async r =>
        {
            var before = IpAddresses();
            var dry = new FixesService(new TweakContext(_logger, _store, dryRun: true));
            var results = await dry.RunAsync(FixesService.Actions.First(a => a.Key == "ip-renew"), null, CancellationToken.None).ConfigureAwait(false);
            var after = IpAddresses();
            r.Evidence["modo"] = "simulação (derruba o acesso remoto)";
            r.Evidence["comandos"] = string.Join(" | ", results.Select(s => $"{s.Display} => {s.Output}"));
            if (results.Count == 0 || results.Any(s => s.Output != "[simulação]")) r.Fail("Algum comando de renovar o IP não rodou em simulação.");
            if (!before.SequenceEqual(after)) r.Fail("O endereço IP mudou durante a simulação.");
        }).ConfigureAwait(false);

        if (_fixesStop) { Skip("fixes.browser-cache", SelfTestStatus.Pulado, "Suíte interrompida: sem conexão depois de um teste anterior."); return; }
        await Test("fixes.browser-cache", async r =>
        {
            var category = CleanupService.Categories().First(c => c.Kind == CleanupKind.BrowserCache);
            var dirs = category.Browsers ?? [];
            if (dirs.Count == 0) { r.Status = SelfTestStatus.NaoAplicavel; r.Note("Nenhum cache de navegador encontrado."); return; }
            var service = new CleanupService(_ctx.Shell, _logger, dryRun: false);
            var open = dirs.Select(d => d.Process).Distinct(StringComparer.OrdinalIgnoreCase).Where(p => service.IsProcessRunning(p)).ToList();
            var keep = ProfileFiles(dirs);
            long before = dirs.Sum(d => MeasureDirectory(d.Path));
            var result = await service.CleanAsync([category]).ConfigureAwait(false);
            long after = dirs.Sum(d => MeasureDirectory(d.Path));
            var keepAfter = ProfileFiles(dirs);
            r.Evidence["pastas_de_cache"] = dirs.Count;
            r.Evidence["navegadores_abertos"] = string.Join(",", open);
            r.Evidence["pulados_pelo_app"] = string.Join(",", result.SkippedOpen ?? []);
            r.Evidence["medido_antes"] = before;
            r.Evidence["medido_depois"] = after;
            r.Evidence["liberado_informado"] = result.FreedBytes;
            r.Evidence["liberado_medido"] = before - after;
            r.Evidence["arquivos_apagados"] = result.DeletedFiles;
            r.Evidence["em_uso_ignorados"] = result.SkippedFiles;
            r.Evidence["dados_do_perfil_conferidos"] = keep.Count;
            if (result.Simulated) r.Fail("A limpeza rodou simulada.");
            var openBrowsers = dirs.Where(d => open.Contains(d.Process, StringComparer.OrdinalIgnoreCase)).Select(d => d.Browser).Distinct().Order().ToList();
            if (!openBrowsers.SequenceEqual((result.SkippedOpen ?? []).Order())) r.Fail("Os navegadores pulados não são os que estavam abertos.");
            var changed = keep.Where(k => !keepAfter.TryGetValue(k.Key, out var v) || v != k.Value).Select(k => k.Key).ToList();
            if (changed.Count > 0) r.Fail($"Dados do perfil mudaram (senhas, histórico, favoritos): {string.Join("; ", changed.Select(Path.GetFileName))}");
            long tolerance = Math.Max(5L * 1024 * 1024, (before - after) / 20);
            if (Math.Abs(result.FreedBytes - (before - after)) > tolerance)
                r.Warn("Liberado informado difere do medido além da tolerância.");
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Roda uma correção de verdade com foto dos serviços antes e depois e ping em seguida. Os serviços que ela
    /// reinicia precisam estar rodando antes (senão é Pulado) e voltar rodando; nenhum serviço proibido pode mudar.
    /// </summary>
    private async Task RunFixAsync(FixesService service, string key, Func<SelfTestResult, Task>? verify,
        Func<SelfTestResult, string?>? precondition = null)
    {
        string name = $"fixes.{key}";
        if (_fixesStop) { Skip(name, SelfTestStatus.Pulado, "Suíte interrompida: sem conexão depois de um teste anterior."); return; }
        await Test(name, async r =>
        {
            var action = FixesService.Actions.First(a => a.Key == key);
            var states0 = StateSnapshot.ReadServiceStates();
            foreach (var s in FixServices[key])
            {
                string state = states0.TryGetValue(s, out var v) ? v : "(não existe)";
                r.Evidence[$"{s}_antes"] = state;
                if (state != "Running")
                {
                    r.Status = state == "(não existe)" ? SelfTestStatus.NaoAplicavel : SelfTestStatus.Pulado;
                    r.Note($"{s} não estava rodando ({state}): o autoteste não liga serviço parado.");
                    return;
                }
            }
            if (precondition?.Invoke(r) is { } reason) { r.Status = SelfTestStatus.Pulado; r.Note(reason); return; }

            var results = await service.RunAsync(action, null, CancellationToken.None).ConfigureAwait(false);
            r.Evidence["comandos"] = string.Join(" | ", results.Select(s => $"{s.Display} => {(s.Success ? "ok" : "FALHOU")}: {s.Output.Replace(Environment.NewLine, " ")}"));
            if (results.Count == 0) r.Fail("Nenhuma etapa foi executada.");
            foreach (var s in results.Where(s => !s.Success)) r.Fail($"Etapa falhou: {s.Display}.");
            if (results.Any(s => s.Output == "[simulação]")) r.Fail("A correção rodou simulada.");

            // net start devolve quando o serviço sobe; ainda assim dá alguns segundos para o estado aparecer.
            IReadOnlyDictionary<string, string> states1 = StateSnapshot.ReadServiceStates();
            for (int i = 0; i < 10 && FixServices[key].Any(s => !states1.TryGetValue(s, out var st) || st != "Running"); i++)
            {
                await Task.Delay(1000).ConfigureAwait(false);
                states1 = StateSnapshot.ReadServiceStates();
            }
            foreach (var s in FixServices[key])
            {
                string state = states1.TryGetValue(s, out var v) ? v : "(não existe)";
                r.Evidence[$"{s}_depois"] = state;
                if (state != "Running") r.Fail($"{s} não voltou a rodar ({state}).");
            }
            foreach (var s in ForbiddenServices)
            {
                states0.TryGetValue(s, out var a);
                states1.TryGetValue(s, out var b);
                if (a != b) r.Fail($"Serviço proibido mudou de estado: {s} {a} → {b}.");
            }
            var changed = states0.Where(kv => states1.TryGetValue(kv.Key, out var v) && v != kv.Value && !FixServices[key].Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
                .Select(kv => $"{kv.Key} {kv.Value}→{states1[kv.Key]}").ToList();
            // Serviços com gatilho sobem e descem sozinhos; ficam como evidência, não como falha.
            r.Evidence["outros_servicos_que_mudaram"] = changed.Count == 0 ? "nenhum" : string.Join("; ", changed);

            if (verify is not null) await verify(r).ConfigureAwait(false);

            bool ping = await PingOkAsync().ConfigureAwait(false);
            r.Evidence["ping_1.1.1.1"] = ping ? "ok" : "FALHOU";
            if (!ping) { _fixesStop = true; r.Fail("Sem resposta do ping 1.1.1.1 depois da correção: a suíte para aqui."); }
        }).ConfigureAwait(false);
    }

    private static int[] ExplorerPids()
    {
        var list = Process.GetProcessesByName("explorer");
        try { return list.Select(p => p.Id).Order().ToArray(); }
        finally { foreach (var p in list) p.Dispose(); }
    }

    private static List<string> IpAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(a => $"{n.Id}:{a.Address}"))
            .Order(StringComparer.Ordinal).ToList();

    /// <summary>Tamanho e data dos dados do perfil que a limpeza nunca pode tocar (ao lado das pastas de cache).</summary>
    private static Dictionary<string, string> ProfileFiles(IEnumerable<BrowserCacheDir> dirs)
    {
        string[] names = ["Login Data", "History", "Bookmarks", "Cookies", "Web Data", "Preferences", "places.sqlite", "logins.json", "cookies.sqlite"];
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in dirs)
        {
            var parent = Path.GetDirectoryName(d.Path.TrimEnd('\\'));
            if (parent is null) continue;
            // Firefox: o cache fica em Local, os dados do perfil em Roaming com o mesmo nome de pasta.
            var roaming = parent.Replace(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), StringComparison.OrdinalIgnoreCase);
            foreach (var folder in new[] { parent, roaming }.Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (var n in names)
                {
                    var f = Path.Combine(folder, n);
                    if (File.Exists(f)) { var i = new FileInfo(f); map[f] = $"{i.Length}:{i.LastWriteTimeUtc.Ticks}"; }
                }
        }
        return map;
    }
}
