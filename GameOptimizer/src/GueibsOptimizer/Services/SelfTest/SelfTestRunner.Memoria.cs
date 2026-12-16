namespace GueibsOptimizer.Services.SelfTest;

/// <summary>
/// Suíte memoria (3.5): lê a memória livre e em espera pelos contadores do Windows e esvazia a lista em espera uma vez,
/// como o Modo Jogo faria. Não deixa nada alterado: o Windows volta a encher o cache de arquivos sozinho.
/// </summary>
public sealed partial class SelfTestRunner
{
    private async Task MemoriaSuiteAsync()
    {
        await Test("memoria.le-livre-e-em-espera", r =>
        {
            var m = StandbyMemoryNative.Read();
            r.Evidence["leu"] = m is not null;
            if (m is null) { r.Fail("Não foi possível ler os contadores de memória."); return Task.CompletedTask; }
            r.Evidence["livre_mb"] = m.FreeBytes / (1024 * 1024);
            r.Evidence["em_espera_mb"] = m.StandbyBytes / (1024 * 1024);
            r.Evidence["total_mb"] = m.TotalBytes / (1024 * 1024);
            if (m.TotalBytes == 0 || m.FreeBytes + m.StandbyBytes > m.TotalBytes) r.Fail("Números impossíveis: livre + em espera maior que o total.");
            return Task.CompletedTask;
        }).ConfigureAwait(false);

        await Test("memoria.esvazia-a-lista-em-espera", async r =>
        {
            var before = StandbyMemoryNative.Read();
            bool ok = StandbyMemoryNative.Purge();
            await Task.Delay(1000).ConfigureAwait(false);
            var after = StandbyMemoryNative.Read();
            r.Evidence["windows_aceitou"] = ok;
            r.Evidence["em_espera_antes_mb"] = before is null ? -1 : (long)(before.StandbyBytes / (1024 * 1024));
            r.Evidence["em_espera_depois_mb"] = after is null ? -1 : (long)(after.StandbyBytes / (1024 * 1024));
            r.Evidence["livre_antes_mb"] = before is null ? -1 : (long)(before.FreeBytes / (1024 * 1024));
            r.Evidence["livre_depois_mb"] = after is null ? -1 : (long)(after.FreeBytes / (1024 * 1024));
            if (!ok) r.Fail("O Windows recusou esvaziar a lista em espera.");
            else if (before is not null && after is not null && before.StandbyBytes > 512UL * 1024 * 1024 && after.StandbyBytes >= before.StandbyBytes)
                r.Fail("O Windows aceitou, mas a memória em espera não diminuiu.");
        }, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
    }
}
