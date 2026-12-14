using System.Diagnostics;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

/// <summary>Leitura de um processo da sessão da pessoa: tempo de CPU acumulado e prioridade atual.</summary>
public sealed record ProcessCpuSample(int Pid, string ExeName, DateTime StartTimeUtc, TimeSpan TotalCpu, ProcessPriorityClass Priority);

/// <summary>Processo que o balanceador abaixou (também gravado na sessão do Modo Jogo, caso o app caia no meio).</summary>
public sealed class LoweredProcess
{
    public int Pid { get; set; }
    public string ExeName { get; set; } = string.Empty;
    public DateTime StartTimeUtc { get; set; }
}

/// <summary>
/// 3.0: durante o jogo, abaixa para "Abaixo do normal" a prioridade de programas em segundo plano que estão usando muita
/// CPU, e devolve "Normal" quando eles se acalmam ou quando o jogo fecha. O jogo continua com a prioridade que tinha;
/// os outros só passam a ceder a vez quando disputam o processador. Lógica pura: o Windows entra pelo
/// <see cref="IGameModeSystem"/>.
/// <list type="bullet">
/// <item>Só mexe em processo com prioridade Normal (nunca em Alta, Tempo real ou algo que a pessoa já ajustou).</item>
/// <item>Nunca mexe no Windows, em segurança, anti-cheat, lançadores, no próprio app, nos jogos nem na lista "Nunca abaixar".</item>
/// <item>Devolve só se a prioridade ainda é a que o app colocou; se alguém trocou, fica como a pessoa deixou.</item>
/// </list>
/// </summary>
public sealed class BackgroundBalancer(IGameModeSystem sys, Logger logger, bool dryRun)
{
    /// <summary>Uso mínimo de CPU (porcentagem do total do PC) para abaixar, em duas verificações seguidas.</summary>
    public const double LowerAtPercent = 10;

    /// <summary>Abaixo disso, o programa conta como calmo.</summary>
    public const double CalmBelowPercent = 3;

    /// <summary>Verificações seguidas acima do limite antes de abaixar (com o Modo Jogo verificando a cada 5 s, cerca de 10 s).</summary>
    public const int HotTicksToLower = 2;

    /// <summary>Verificações seguidas calmo antes de devolver Normal (cerca de 15 s).</summary>
    public const int CalmTicksToRestore = 3;

    private sealed class Tracked
    {
        public TimeSpan LastCpu;
        public DateTime LastSeenUtc;
        public int HotTicks;
        public int CalmTicks;
        public bool Lowered;
        public string ExeName = string.Empty;
    }

    private readonly Dictionary<(int Pid, DateTime Start), Tracked> _tracked = [];
    private readonly HashSet<(int Pid, DateTime Start)> _everLowered = [];

    /// <summary>Quantos processos foram abaixados nesta sessão (contando cada processo uma vez).</summary>
    public int LoweredCount => _everLowered.Count;

    /// <summary>Quantos voltaram para Normal pelo app.</summary>
    public int RestoredCount { get; private set; }

    /// <summary>Abaixados agora (para gravar na sessão).</summary>
    public IReadOnlyList<LoweredProcess> Lowered =>
        _tracked.Where(kv => kv.Value.Lowered)
            .Select(kv => new LoweredProcess { Pid = kv.Key.Pid, StartTimeUtc = kv.Key.Start, ExeName = kv.Value.ExeName })
            .ToList();

    /// <summary>Porcentagem do processador inteiro (todos os núcleos) usada entre duas leituras.</summary>
    public static double CpuPercent(TimeSpan cpuDelta, TimeSpan wallDelta, int cores)
    {
        if (wallDelta <= TimeSpan.Zero || cores <= 0 || cpuDelta < TimeSpan.Zero) return 0;
        double p = cpuDelta.TotalMilliseconds / (wallDelta.TotalMilliseconds * cores) * 100;
        return double.IsFinite(p) ? Math.Clamp(p, 0, 100) : 0;
    }

    /// <summary>Motivo para nunca abaixar este processo (null = pode).</summary>
    public static bool IsExempt(string exeName, IReadOnlySet<string> games, IReadOnlySet<string> neverLower)
    {
        var n = GameModeService.Normalize(exeName);
        return GameModeService.ProtectedApps.Contains(n) || games.Contains(n) || neverLower.Contains(n);
    }

    /// <summary>Uma verificação. Devolve true se a lista de abaixados mudou (para gravar a sessão).</summary>
    public bool Tick(DateTime nowUtc, IReadOnlySet<string> games, IReadOnlySet<string> neverLower)
    {
        // Nomes da lista "Nunca abaixar" podem vir sem ".exe" ou com maiúsculas.
        neverLower = neverLower.Select(GameModeService.Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        games = games.Select(GameModeService.Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var samples = sys.SampleCpu();
        int cores = Math.Max(1, sys.ProcessorCount);
        bool changed = false;
        var seen = new HashSet<(int, DateTime)>();

        foreach (var s in samples)
        {
            var key = (s.Pid, s.StartTimeUtc);
            seen.Add(key);
            if (!_tracked.TryGetValue(key, out var t))
            {
                _tracked[key] = new Tracked { LastCpu = s.TotalCpu, LastSeenUtc = nowUtc, ExeName = GameModeService.Normalize(s.ExeName) };
                continue; // a primeira leitura só serve de base
            }
            double cpu = CpuPercent(s.TotalCpu - t.LastCpu, nowUtc - t.LastSeenUtc, cores);
            t.LastCpu = s.TotalCpu;
            t.LastSeenUtc = nowUtc;

            if (t.Lowered)
            {
                // Na simulação a prioridade nunca mudou de verdade; fora dela, se não é mais a que o app colocou, alguém trocou.
                if (!dryRun && s.Priority != ProcessPriorityClass.BelowNormal)
                {
                    t.Lowered = false;
                    changed = true;
                    logger.Info($"Prioridade: {t.ExeName} teve a prioridade trocada por outro programa ou pela pessoa; ficou como está.");
                    continue;
                }
                t.CalmTicks = cpu < CalmBelowPercent ? t.CalmTicks + 1 : 0;
                if (t.CalmTicks >= CalmTicksToRestore && Restore(s.Pid, s.StartTimeUtc, t, "acalmou"))
                    changed = true;
                continue;
            }

            if (IsExempt(s.ExeName, games, neverLower) || s.Priority != ProcessPriorityClass.Normal)
            {
                t.HotTicks = 0;
                continue;
            }
            t.HotTicks = cpu >= LowerAtPercent ? t.HotTicks + 1 : 0;
            if (t.HotTicks < HotTicksToLower) continue;

            t.HotTicks = 0;
            t.CalmTicks = 0;
            string pct = cpu.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
            if (dryRun)
            {
                logger.Simulated($"Prioridade: {t.ExeName} (usando {pct}% da CPU) seria abaixada para Abaixo do normal durante o jogo");
                t.Lowered = true;
                _everLowered.Add(key);
                changed = true;
            }
            else if (sys.TrySetPriority(s.Pid, s.StartTimeUtc, ProcessPriorityClass.BelowNormal))
            {
                logger.Info($"Prioridade: {t.ExeName} (usando {pct}% da CPU) abaixada para Abaixo do normal durante o jogo.");
                t.Lowered = true;
                _everLowered.Add(key);
                changed = true;
            }
            else logger.Warn($"Prioridade: não foi possível abaixar {t.ExeName}; ficou como estava.");
        }

        // Processo que fechou: sai da lista (a prioridade morre com ele).
        foreach (var gone in _tracked.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            if (_tracked[gone].Lowered) changed = true;
            _tracked.Remove(gone);
        }
        return changed;
    }

    /// <summary>O jogo fechou (ou o Modo Jogo foi desligado): devolve Normal a todos os que o app abaixou e ainda estão assim.</summary>
    public void RestoreAll()
    {
        var current = sys.SampleCpu().ToDictionary(s => (s.Pid, s.StartTimeUtc));
        foreach (var (key, t) in _tracked.Where(kv => kv.Value.Lowered).ToList())
        {
            if (!current.TryGetValue(key, out var s)) continue;
            if (!dryRun && s.Priority != ProcessPriorityClass.BelowNormal)
            {
                logger.Info($"Prioridade: {t.ExeName} teve a prioridade trocada durante o jogo; ficou como está.");
                continue;
            }
            Restore(key.Pid, key.Start, t, "o jogo fechou");
        }
        _tracked.Clear();
    }

    /// <summary>Depois de o app cair no meio do jogo: devolve Normal aos processos gravados que ainda estão abaixados.</summary>
    public static int Recover(IGameModeSystem sys, IEnumerable<LoweredProcess> lowered, Logger logger)
    {
        var current = sys.SampleCpu().ToDictionary(s => (s.Pid, s.StartTimeUtc));
        int restored = 0;
        foreach (var l in lowered)
        {
            // Mesmo PID e mesma hora de início: é o mesmo processo (o Windows reaproveita PIDs).
            if (!current.TryGetValue((l.Pid, l.StartTimeUtc), out var s) || s.Priority != ProcessPriorityClass.BelowNormal) continue;
            if (sys.TrySetPriority(l.Pid, l.StartTimeUtc, ProcessPriorityClass.Normal))
            {
                restored++;
                logger.Info($"Prioridade: {l.ExeName} voltou para Normal (o app tinha fechado no meio do jogo).");
            }
        }
        return restored;
    }

    private bool Restore(int pid, DateTime start, Tracked t, string why)
    {
        if (dryRun)
        {
            logger.Simulated($"Prioridade: {t.ExeName} voltaria para Normal ({why})");
            t.Lowered = false;
            RestoredCount++;
            return true;
        }
        if (sys.TrySetPriority(pid, start, ProcessPriorityClass.Normal))
        {
            logger.Info($"Prioridade: {t.ExeName} voltou para Normal ({why}).");
            t.Lowered = false;
            RestoredCount++;
            return true;
        }
        logger.Warn($"Prioridade: não foi possível devolver Normal para {t.ExeName}.");
        return false;
    }
}
