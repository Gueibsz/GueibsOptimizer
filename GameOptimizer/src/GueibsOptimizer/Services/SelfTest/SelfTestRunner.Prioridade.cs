using System.Diagnostics;
using System.IO;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services.SelfTest;

/// <summary>
/// Suíte prioridade (3.0): o Modo Jogo de verdade, só com a opção "Abaixar a prioridade de programas pesados em segundo
/// plano" (sem trocar plano, sem fechar nada, sem liberar RAM). O autoteste cria o próprio cenário e encerra tudo no fim:
/// o "jogo" é um ping em 127.0.0.1 (não sai do PC) e o programa pesado é um PowerShell que ocupa alguns núcleos por
/// tempo limitado. Confere: o pesado é abaixado e o jogo não; a prioridade volta quando o jogo fecha; e a recuperação
/// depois de o app "cair" no meio devolve a prioridade. Outros programas pesados da pessoa nesse intervalo também podem
/// ser abaixados (é a função funcionando); todos voltam no fim e aparecem no log do teste.
/// </summary>
public sealed partial class SelfTestRunner
{
    private const string PriorityGame = "ping.exe";

    private async Task PrioridadeSuiteAsync()
    {
        string sessionFile = Path.Combine(_workDir, "selftest-gamemode-session.json");
        if (File.Exists(sessionFile)) File.Delete(sessionFile);
        var sys = new RealGameModeSystem(_ctx.Shell, new MemoryCleanerService(_logger, dryRun: false), _logger);
        var games = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { PriorityGame };
        GameModeService NewService() => new(sys, () => games,
            () => new GameModeOptions(SwitchPowerPlan: false, CloseApps: [], ReopenApps: false, FreeRam: false, LowerBackground: true, NeverLower: []),
            _logger, dryRun: false, sessionFile);

        int cores = Environment.ProcessorCount;
        int threads = Math.Max(2, (int)Math.Ceiling(cores * 0.3));
        Process? burner = null;
        Process? game = null;
        var services = new List<GameModeService>();
        try
        {
            burner = StartBurner(threads, seconds: 240);
            game = StartFakeGame();
            var svc = NewService();
            services.Add(svc);

            await Test("prioridade.abaixa-o-pesado", async r =>
            {
                r.Evidence["nucleos"] = cores;
                r.Evidence["threads_do_programa_pesado"] = threads;
                r.Evidence["programa_pesado"] = $"powershell.exe (PID {burner.Id})";
                r.Evidence["jogo"] = $"{PriorityGame} (PID {game.Id})";
                r.Evidence["prioridade_do_pesado_antes"] = PriorityOf(burner);
                var seconds = await TickUntilAsync(svc, () => PriorityOf(burner) == "BelowNormal", TimeSpan.FromSeconds(60)).ConfigureAwait(false);
                r.Evidence["segundos_ate_abaixar"] = seconds;
                r.Evidence["prioridade_do_pesado_durante"] = PriorityOf(burner);
                r.Evidence["prioridade_do_jogo_durante"] = PriorityOf(game);
                r.Evidence["sessao_gravada_em_disco"] = File.Exists(sessionFile);
                if (seconds is null) r.Fail("O programa pesado não foi abaixado em 60 s.");
                if (PriorityOf(game) != "Normal") r.Fail("A prioridade do jogo mudou.");
                if (!File.Exists(sessionFile)) r.Fail("A sessão não foi gravada em disco (a recuperação depois de travar não funcionaria).");
            }, TimeSpan.FromMinutes(2)).ConfigureAwait(false);

            await Test("prioridade.devolve-ao-fechar-o-jogo", async r =>
            {
                StopProcess(game);
                await svc.TickAsync().ConfigureAwait(false);
                r.Evidence["prioridade_do_pesado_depois"] = PriorityOf(burner);
                r.Evidence["abaixados_na_sessao"] = svc.LastSession?.LoweredCount;
                r.Evidence["devolvidos_pelo_app"] = svc.LastSession?.PriorityRestoredCount;
                r.Evidence["sessao_apagada"] = !File.Exists(sessionFile);
                if (svc.LastSession is null) r.Fail("A sessão do Modo Jogo não terminou quando o jogo fechou.");
                if (PriorityOf(burner) != "Normal") r.Fail("O programa pesado não voltou para Normal.");
                if (File.Exists(sessionFile)) r.Fail("A sessão gravada ficou em disco depois do fim do jogo.");
            }, TimeSpan.FromMinutes(1)).ConfigureAwait(false);

            await Test("prioridade.recupera-depois-de-cair", async r =>
            {
                game = StartFakeGame();
                var crashed = NewService();
                services.Add(crashed);
                var seconds = await TickUntilAsync(crashed, () => PriorityOf(burner) == "BelowNormal", TimeSpan.FromSeconds(60)).ConfigureAwait(false);
                r.Evidence["segundos_ate_abaixar"] = seconds;
                if (seconds is null) { r.Fail("O programa pesado não foi abaixado na segunda sessão."); return; }
                // "Queda": a sessão fica aberta e gravada; um Modo Jogo novo (como o app reaberto) faz a recuperação.
                r.Evidence["sessao_gravada_antes"] = File.Exists(sessionFile);
                await NewService().RecoverAsync().ConfigureAwait(false);
                r.Evidence["prioridade_do_pesado_depois_da_recuperacao"] = PriorityOf(burner);
                r.Evidence["sessao_apagada"] = !File.Exists(sessionFile);
                if (PriorityOf(burner) != "Normal") r.Fail("A recuperação não devolveu a prioridade Normal.");
            }, TimeSpan.FromMinutes(2)).ConfigureAwait(false);
        }
        finally
        {
            // Encerra as sessões (devolve qualquer prioridade ainda abaixada) e os processos que o autoteste abriu.
            foreach (var s in services)
            {
                try { await s.StopAsync().ConfigureAwait(false); } catch (Exception ex) { _logger.Warn($"Autoteste: {ex.Message}"); }
            }
            StopProcess(game);
            StopProcess(burner);
            try { if (File.Exists(sessionFile)) File.Delete(sessionFile); } catch (IOException) { }
        }

        await Test("prioridade.nada-ficou-abaixado", r =>
        {
            r.Evidence["programa_pesado_encerrado"] = burner?.HasExited ?? true;
            r.Evidence["jogo_encerrado"] = game?.HasExited ?? true;
            if (burner is { HasExited: false } || game is { HasExited: false }) r.Fail("Um processo do autoteste ficou aberto.");
            return Task.CompletedTask;
        }).ConfigureAwait(false);
    }

    /// <summary>Verifica a cada 5 s (o ritmo do Modo Jogo) até a condição valer. Devolve os segundos ou null.</summary>
    private static async Task<double?> TickUntilAsync(GameModeService svc, Func<bool> done, TimeSpan max)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < max)
        {
            await svc.TickAsync().ConfigureAwait(false);
            if (done()) return Math.Round(sw.Elapsed.TotalSeconds, 1);
            await Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        return null;
    }

    private static string PriorityOf(Process p)
    {
        try
        {
            p.Refresh();
            return p.HasExited ? "encerrado" : p.PriorityClass.ToString();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "ilegível";
        }
    }

    /// <summary>"Jogo" do autoteste: ping no próprio PC (127.0.0.1), que termina sozinho em alguns minutos.</summary>
    private static Process StartFakeGame()
    {
        var psi = new ProcessStartInfo("ping.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var a in new[] { "-n", "300", "127.0.0.1" }) psi.ArgumentList.Add(a);
        var p = Process.Start(psi)!;
        p.OutputDataReceived += (_, _) => { };
        p.BeginOutputReadLine();
        return p;
    }

    /// <summary>Programa pesado do autoteste: ocupa alguns núcleos e termina sozinho depois de <paramref name="seconds"/>.</summary>
    private static Process StartBurner(int threads, int seconds)
    {
        string script =
            "Add-Type -TypeDefinition @'\n" +
            "using System.Diagnostics; using System.Threading;\n" +
            "public static class GueibsBurn {\n" +
            "  public static void Run(int n, int ms) {\n" +
            "    var ts = new Thread[n];\n" +
            "    for (int i = 0; i < n; i++) { ts[i] = new Thread(() => { var sw = Stopwatch.StartNew(); double x = 0; while (sw.ElapsedMilliseconds < ms) { x += 1; } }); ts[i].Start(); }\n" +
            "    foreach (var t in ts) t.Join();\n" +
            "  }\n" +
            "}\n" +
            "'@\n" +
            $"[GueibsBurn]::Run({threads}, {seconds * 1000})";
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in Shell.PowerShellArguments(script)) psi.ArgumentList.Add(a);
        return Process.Start(psi)!;
    }

    private static void StopProcess(Process? p)
    {
        if (p is null) return;
        try { if (!p.HasExited) { p.Kill(entireProcessTree: true); p.WaitForExit(5000); } }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}
