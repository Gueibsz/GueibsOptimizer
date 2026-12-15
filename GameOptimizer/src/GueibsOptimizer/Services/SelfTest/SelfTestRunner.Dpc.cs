using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services.SelfTest;

/// <summary>
/// Suíte dpc (3.2): o medidor de DPC/ISR de verdade, por 10 s. Só leitura: abre a sessão de rastreamento do kernel do
/// app, lê os eventos e fecha. Confere que chegaram DPCs e ISRs com tempos plausíveis, que os endereços viraram nomes
/// de drivers e que a sessão não ficou aberta depois (nem depois de cancelar no meio).
/// </summary>
public sealed partial class SelfTestRunner
{
    private async Task DpcSuiteAsync()
    {
        var monitor = new DpcIsrMonitor(_logger);

        await Test("dpc.mede-10-segundos", async r =>
        {
            r.Evidence["sessao_aberta_antes"] = DpcIsrMonitor.SessionExists();
            int ticks = 0;
            var report = await monitor.MeasureAsync(10, new Progress<int>(_ => ticks++), CancellationToken.None).ConfigureAwait(false);
            r.Evidence["drivers_carregados"] = DpcIsrMonitor.LoadedDrivers().Count;
            r.Evidence["dpcs"] = report.DpcCount;
            r.Evidence["isrs"] = report.IsrCount;
            r.Evidence["maior_dpc_us"] = Math.Round(report.HighestDpcUs, 1);
            r.Evidence["maior_isr_us"] = Math.Round(report.HighestIsrUs, 1);
            r.Evidence["cpu_em_dpc_isr_pct"] = Math.Round(report.CpuPercent, 3);
            r.Evidence["eventos_perdidos"] = report.EventsLost;
            r.Evidence["veredito"] = report.Verdict.ToString();
            r.Evidence["piores_drivers"] = string.Join(", ", report.Drivers.Take(5).Select(d => $"{d.Driver} {d.MaxUs:0} µs"));
            r.Evidence["sem_nome"] = report.Drivers.Where(d => d.Driver == "?").Sum(d => d.DpcCount + d.IsrCount);
            r.Evidence["sessao_aberta_depois"] = DpcIsrMonitor.SessionExists();
            // Qualquer Windows roda DPCs o tempo todo (relógio, rede, disco); zero quer dizer que a leitura não funcionou.
            if (report.DpcCount == 0) r.Fail("Nenhum DPC foi lido em 10 s.");
            if (report.Drivers.Count > 0 && report.Drivers.All(d => d.Driver == "?")) r.Fail("Nenhum endereço virou nome de driver.");
            if (report.HighestDpcUs > 100_000) r.Fail("Maior DPC acima de 100 ms: leitura do relógio errada.");
            if (DpcIsrMonitor.SessionExists()) r.Fail("A sessão de rastreamento ficou aberta depois da medição.");
            if (ticks < 9) r.Warn($"O progresso avisou só {ticks} vezes em 10 s.");
            if (report.IsrCount == 0) r.Warn("Nenhuma ISR lida (alguns PCs registram só DPCs).");
        }, TimeSpan.FromMinutes(1)).ConfigureAwait(false);

        await Test("dpc.cancelar-fecha-a-sessao", async r =>
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                await monitor.MeasureAsync(30, null, cts.Token).ConfigureAwait(false);
                r.Fail("A medição não parou ao cancelar.");
            }
            catch (OperationCanceledException)
            {
                r.Evidence["cancelada"] = true;
            }
            r.Evidence["sessao_aberta_depois"] = DpcIsrMonitor.SessionExists();
            if (DpcIsrMonitor.SessionExists()) r.Fail("A sessão de rastreamento ficou aberta depois de cancelar.");
        }, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
    }
}
