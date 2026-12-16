using System.Diagnostics;
using System.IO;
using System.Text.Json;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services.Tweaks;

namespace GueibsOptimizer.Services;

/// <summary>Um processo em execução, como o Modo Jogo enxerga.</summary>
public sealed record RunningApp(int Pid, string ExeName, string? Path, bool HasWindow);

/// <summary>Tudo o que o Modo Jogo faz no Windows. Nos testes é substituído por um falso.</summary>
public interface IGameModeSystem
{
    IReadOnlyList<RunningApp> ListProcesses();

    /// <summary>Pede para a janela principal fechar (como clicar no X). Nunca encerra à força.</summary>
    bool CloseGracefully(int pid);

    /// <summary>Abre de novo, sem herdar o administrador do app (BUG-044).</summary>
    bool Reopen(string path);

    Task<IReadOnlyList<PowerScheme>> ListPlansAsync();
    Task<bool> SetActivePlanAsync(string guid);
    bool OnBattery { get; }
    Task FreeRamAsync();

    /// <summary>3.0: CPU acumulada e prioridade dos processos da sessão da pessoa que dá para ler.</summary>
    IReadOnlyList<ProcessCpuSample> SampleCpu() => [];

    int ProcessorCount => Environment.ProcessorCount;

    /// <summary>Troca a prioridade só se o processo ainda é o mesmo (mesmo PID e mesma hora de início).</summary>
    bool TrySetPriority(int pid, DateTime startTimeUtc, ProcessPriorityClass priority) => false;

    /// <summary>3.5: memória livre e em espera (null quando não dá para ler).</summary>
    MemoryLists? ReadMemoryLists() => null;

    /// <summary>3.5: esvazia a lista em espera.</summary>
    bool PurgeStandby() => false;
}

/// <summary>Opções do Modo Jogo (salvas em settings.json).</summary>
public sealed record GameModeOptions(bool SwitchPowerPlan, IReadOnlyList<string> CloseApps, bool ReopenApps, bool FreeRam,
    bool LowerBackground = false, IReadOnlyList<string>? NeverLower = null, bool PurgeStandby = false);

/// <summary>O que foi feito ao abrir o jogo, para desfazer ao fechar (também gravado em disco, caso o app caia no meio).</summary>
public sealed class GameModeSession
{
    public string Game { get; set; } = string.Empty;
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
    public string? PreviousPlan { get; set; }
    public string? AppliedPlan { get; set; }
    public List<string> ClosedApps { get; set; } = [];
    public int ClosedCount { get; set; }
    public int ReopenedCount { get; set; }
    public bool Simulated { get; set; }

    /// <summary>3.0: processos com a prioridade abaixada agora (para devolver se o app cair no meio).</summary>
    public List<LoweredProcess> LoweredProcesses { get; set; } = [];
    public int LoweredCount { get; set; }
    public int PriorityRestoredCount { get; set; }

    /// <summary>3.5: quantas vezes a memória em espera foi limpa nesta sessão.</summary>
    public int StandbyPurges { get; set; }
}

public enum GameModeState
{
    Off,
    Waiting,
    Active
}

/// <summary>
/// Modo Jogo automático (2.9): quando um jogo da lista abre, troca para o plano de energia de desempenho, fecha com
/// educação os apps escolhidos e, se pedido, libera RAM. Quando o último jogo fecha, volta o plano anterior e reabre os
/// apps. Nunca encerra processos à força e nunca toca em sistema, segurança, anti-cheat ou lançadores de jogos.
/// </summary>
public sealed class GameModeService : IDisposable
{
    /// <summary>Processos que nunca são fechados: Windows, segurança, anti-cheat, lançadores (fechar pode derrubar o jogo) e o próprio app.</summary>
    public static readonly IReadOnlySet<string> ProtectedApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "dwm.exe", "csrss.exe", "winlogon.exe", "wininit.exe", "services.exe", "lsass.exe", "svchost.exe",
        "smss.exe", "system", "registry", "audiodg.exe", "fontdrvhost.exe", "sihost.exe", "ctfmon.exe", "taskhostw.exe",
        "runtimebroker.exe", "searchhost.exe", "startmenuexperiencehost.exe", "shellexperiencehost.exe", "textinputhost.exe",
        "conhost.exe", "dllhost.exe", "spoolsv.exe", "taskmgr.exe", "msmpeng.exe", "nissrv.exe", "mpdefendercoreservice.exe",
        "securityhealthservice.exe", "securityhealthsystray.exe", "smartscreen.exe", "easyanticheat.exe",
        "easyanticheat_eos.exe", "eac_launcher.exe", "beservice.exe", "bedaisy.exe", "vgc.exe", "vgtray.exe", "faceit.exe",
        "faceitservice.exe", "gameguard.exe", "steam.exe", "steamwebhelper.exe", "epicgameslauncher.exe",
        "riotclientservices.exe", "riotclientux.exe", "battle.net.exe", "eadesktop.exe", "ealauncher.exe", "upc.exe",
        "ubisoftconnect.exe", "gogalaxy.exe", "xboxpcapp.exe", "gamingservices.exe", "gueibsoptimizer.exe", "presentmon.exe"
    };

    private readonly IGameModeSystem _sys;
    private readonly Func<IReadOnlySet<string>> _games;
    private readonly Func<GameModeOptions> _options;
    private readonly Logger _logger;
    private readonly bool _dryRun;
    private readonly string _sessionFile;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Timer? _timer;
    private BackgroundBalancer? _balancer;
    private StandbyCleaner? _standby;
    private readonly Func<DateTime> _utcNow;
    private HashSet<string> _libraryGames = new(StringComparer.OrdinalIgnoreCase);

    public GameModeService(IGameModeSystem sys, Func<IReadOnlySet<string>> games, Func<GameModeOptions> options,
        Logger logger, bool dryRun, string? sessionFile = null, Func<DateTime>? utcNow = null)
    {
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _sys = sys;
        _games = games;
        _options = options;
        _logger = logger;
        _dryRun = dryRun;
        _sessionFile = sessionFile ?? Path.Combine(AppPaths.DataDirectory, "gamemode-session.json");
    }

    public GameModeSession? Session { get; private set; }
    public GameModeSession? LastSession { get; private set; }
    public GameModeState State => _timer is null ? GameModeState.Off : Session is null ? GameModeState.Waiting : GameModeState.Active;
    public bool IsRunning => _timer is not null;

    /// <summary>Disparado quando o estado muda (fora da thread da interface).</summary>
    public event Action? Changed;

    /// <summary>Nome normalizado ("app.exe", minúsculas).</summary>
    public static string Normalize(string name)
    {
        var n = System.IO.Path.GetFileName(name.Trim()).ToLowerInvariant();
        return n.EndsWith(".exe", StringComparison.Ordinal) ? n : n + ".exe";
    }

    /// <summary>Motivo para não aceitar o app na lista de fechar (null = pode).</summary>
    public static string? RejectReason(string exeName, IReadOnlySet<string> games)
    {
        var n = Normalize(exeName);
        if (n == ".exe") return "Nome vazio.";
        if (ProtectedApps.Contains(n)) return "Este programa é do Windows, de segurança, anti-cheat ou lançador de jogos e nunca é fechado.";
        if (games.Contains(n)) return "Este programa está na lista de jogos.";
        return null;
    }

    /// <summary>Executáveis dos jogos de Meus Jogos (somados à lista do Game Booster).</summary>
    public void UpdateLibraryGames(IEnumerable<string> exeNames) =>
        _libraryGames = exeNames.Where(e => !string.IsNullOrWhiteSpace(e)).Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Jogos que abrem o Modo Jogo: lista do Game Booster + Meus Jogos.</summary>
    public IReadOnlySet<string> Games => AllGames();

    private HashSet<string> AllGames()
    {
        var set = _games().Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        set.UnionWith(_libraryGames);
        return set;
    }

    public void Start()
    {
        if (_timer is not null) return;
        _timer = new Timer(_ => _ = SafeTickAsync(), null, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        _logger.Info(_dryRun ? "Modo Jogo automático ativado (simulação)." : "Modo Jogo automático ativado.");
        Changed?.Invoke();
    }

    /// <summary>Desliga e, se houver uma sessão aberta, desfaz tudo agora.</summary>
    public async Task StopAsync()
    {
        _timer?.Dispose();
        _timer = null;
        await _gate.WaitAsync().ConfigureAwait(false);
        try { if (Session is not null) await EndSessionAsync().ConfigureAwait(false); }
        finally { _gate.Release(); }
        _logger.Info("Modo Jogo automático desativado.");
        Changed?.Invoke();
    }

    private async Task SafeTickAsync()
    {
        try { await TickAsync().ConfigureAwait(false); }
        catch (Exception ex) { _logger.Error("Modo Jogo: falha na verificação", ex); }
    }

    /// <summary>Uma verificação: abre a sessão quando um jogo aparece e fecha quando o último jogo sai.</summary>
    public async Task TickAsync()
    {
        if (!await _gate.WaitAsync(0).ConfigureAwait(false)) return;
        try
        {
            var games = AllGames();
            var running = _sys.ListProcesses();
            var game = running.FirstOrDefault(p => games.Contains(Normalize(p.ExeName)));
            if (Session is null && game is not null) await StartSessionAsync(Normalize(game.ExeName), running, games).ConfigureAwait(false);
            else if (Session is not null && game is null) await EndSessionAsync().ConfigureAwait(false);
            else if (Session is not null)
            {
                BalanceTick(games);
                StandbyTick();
            }
        }
        finally { _gate.Release(); }
    }

    private async Task StartSessionAsync(string game, IReadOnlyList<RunningApp> running, IReadOnlySet<string> games)
    {
        var opt = _options();
        var s = new GameModeSession { Game = game, Simulated = _dryRun };
        _logger.Info($"Modo Jogo: {game} abriu.");

        if (opt.SwitchPowerPlan)
        {
            if (_sys.OnBattery) _logger.Info("Modo Jogo: notebook na bateria; o plano de energia não é trocado.");
            else
            {
                var plans = await _sys.ListPlansAsync().ConfigureAwait(false);
                var active = plans.FirstOrDefault(p => p.Active)?.Guid;
                var target = PickPerformancePlan(plans);
                if (target is null) _logger.Info("Modo Jogo: nenhum plano de alto desempenho encontrado; o plano não é trocado.");
                else if (string.Equals(active, target, StringComparison.OrdinalIgnoreCase)) _logger.Info("Modo Jogo: o plano de desempenho já está ativo.");
                else if (_dryRun)
                {
                    _logger.Simulated($"Modo Jogo: o plano de energia seria trocado para {NameOf(plans, target)} e voltaria ao fechar o jogo");
                    s.PreviousPlan = active;
                    s.AppliedPlan = target;
                }
                else if (await _sys.SetActivePlanAsync(target).ConfigureAwait(false))
                {
                    s.PreviousPlan = active;
                    s.AppliedPlan = target;
                    _logger.Info($"Modo Jogo: plano de energia trocado para {NameOf(plans, target)}.");
                }
                else _logger.Warn("Modo Jogo: não foi possível trocar o plano de energia.");
            }
        }

        var closeList = opt.CloseApps.Select(Normalize).Where(n => RejectReason(n, games) is null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var app in running.Where(p => closeList.Contains(Normalize(p.ExeName))))
        {
            if (!app.HasWindow)
            {
                _logger.Info($"Modo Jogo: {app.ExeName} não tem janela para fechar; ficou aberto (o app nunca encerra à força).");
                continue;
            }
            if (_dryRun)
            {
                _logger.Simulated($"Modo Jogo: {app.ExeName} seria fechado{(opt.ReopenApps ? " e reaberto ao fim do jogo" : "")}");
                s.ClosedCount++;
                if (opt.ReopenApps && app.Path is { } p0 && !s.ClosedApps.Contains(p0, StringComparer.OrdinalIgnoreCase)) s.ClosedApps.Add(p0);
                continue;
            }
            if (_sys.CloseGracefully(app.Pid))
            {
                _logger.Info($"Modo Jogo: {app.ExeName} fechado.");
                s.ClosedCount++;
                if (opt.ReopenApps && app.Path is { } p && !s.ClosedApps.Contains(p, StringComparer.OrdinalIgnoreCase)) s.ClosedApps.Add(p);
            }
            else _logger.Warn($"Modo Jogo: {app.ExeName} não fechou; ficou aberto.");
        }

        if (opt.FreeRam)
        {
            if (_dryRun) _logger.Simulated("Modo Jogo: a memória dos outros processos seria liberada");
            else await _sys.FreeRamAsync().ConfigureAwait(false);
        }

        if (opt.LowerBackground) _balancer = new BackgroundBalancer(_sys, _logger, _dryRun);
        if (opt.PurgeStandby) _standby = new StandbyCleaner(_logger, _dryRun);

        Session = s;
        Persist(s);
        Changed?.Invoke();
        BalanceTick(games); // primeira leitura de CPU (base)
    }

    /// <summary>3.5: limpa a memória em espera quando falta memória livre (só se a opção estava ligada quando o jogo abriu).</summary>
    private void StandbyTick()
    {
        if (_standby is null || Session is not { } s) return;
        if (_standby.Tick(_utcNow(), _sys.ReadMemoryLists, _sys.PurgeStandby))
        {
            s.StandbyPurges = _standby.Purges;
            Persist(s);
            Changed?.Invoke();
        }
    }

    /// <summary>3.0: abaixa ou devolve a prioridade dos programas em segundo plano (só se a opção estava ligada quando o jogo abriu).</summary>
    private void BalanceTick(IReadOnlySet<string> games)
    {
        if (_balancer is null || Session is not { } s) return;
        var never = (_options().NeverLower ?? []).Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_balancer.Tick(_utcNow(), games, never))
        {
            s.LoweredProcesses = _balancer.Lowered.ToList();
            s.LoweredCount = _balancer.LoweredCount;
            Persist(s);
            Changed?.Invoke();
        }
    }

    private async Task EndSessionAsync()
    {
        var s = Session!;
        _logger.Info($"Modo Jogo: {s.Game} fechou; desfazendo.");
        _standby = null;
        if (_balancer is { } b)
        {
            b.RestoreAll();
            s.LoweredCount = b.LoweredCount;
            s.PriorityRestoredCount = b.RestoredCount;
            s.LoweredProcesses = [];
            _balancer = null;
        }
        await RestorePlanAsync(s).ConfigureAwait(false);

        var running = _sys.ListProcesses().Select(p => p.Path).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in s.ClosedApps)
        {
            // Na simulação o app nunca foi fechado de verdade: só diz o que seria feito.
            if (_dryRun || s.Simulated) { _logger.Simulated($"Modo Jogo: {System.IO.Path.GetFileName(path)} seria reaberto"); continue; }
            if (running.Contains(path)) continue; // a pessoa já abriu de novo
            if (_sys.Reopen(path))
            {
                s.ReopenedCount++;
                _logger.Info($"Modo Jogo: {System.IO.Path.GetFileName(path)} reaberto.");
            }
            else _logger.Warn($"Modo Jogo: não foi possível reabrir {System.IO.Path.GetFileName(path)}.");
        }

        LastSession = s;
        Session = null;
        DeletePersisted();
        Changed?.Invoke();
    }

    /// <summary>Volta o plano anterior, mas só se o ativo ainda é o que o Modo Jogo colocou (a pessoa pode ter trocado).</summary>
    private async Task RestorePlanAsync(GameModeSession s)
    {
        if (s.AppliedPlan is null || s.PreviousPlan is null) return;
        if (s.Simulated || _dryRun)
        {
            _logger.Simulated("Modo Jogo: o plano de energia anterior seria reativado");
            return;
        }
        var plans = await _sys.ListPlansAsync().ConfigureAwait(false);
        var active = plans.FirstOrDefault(p => p.Active)?.Guid;
        if (!string.Equals(active, s.AppliedPlan, StringComparison.OrdinalIgnoreCase))
        {
            _logger.Info("Modo Jogo: o plano de energia foi trocado durante o jogo; ficou como está.");
            return;
        }
        if (!plans.Any(p => string.Equals(p.Guid, s.PreviousPlan, StringComparison.OrdinalIgnoreCase)))
        {
            _logger.Warn("Modo Jogo: o plano de energia anterior não existe mais; ficou como está.");
            return;
        }
        if (await _sys.SetActivePlanAsync(s.PreviousPlan).ConfigureAwait(false))
            _logger.Info($"Modo Jogo: plano de energia anterior ({NameOf(plans, s.PreviousPlan)}) reativado.");
        else _logger.Warn("Modo Jogo: não foi possível reativar o plano de energia anterior.");
    }

    /// <summary>Se o app fechou no meio de uma sessão, volta o plano de energia na próxima vez que abrir.</summary>
    public async Task RecoverAsync()
    {
        if (!File.Exists(_sessionFile)) return;
        try
        {
            var s = JsonSerializer.Deserialize<GameModeSession>(File.ReadAllText(_sessionFile));
            if (s is not null && !s.Simulated && !_dryRun)
            {
                // BUG-052: diz só o que de fato vai ser desfeito.
                var undo = new List<string>();
                if (s.AppliedPlan is not null && s.PreviousPlan is not null) undo.Add("o plano de energia");
                if (s.LoweredProcesses.Count > 0) undo.Add("a prioridade dos programas abaixados");
                _logger.Warn(undo.Count == 0
                    ? $"Modo Jogo: a sessão de {s.Game} não terminou (o app fechou no meio); não havia nada para desfazer."
                    : $"Modo Jogo: a sessão de {s.Game} não terminou (o app fechou no meio). Voltando {string.Join(" e ", undo)}.");
                await RestorePlanAsync(s).ConfigureAwait(false);
                if (s.LoweredProcesses.Count > 0) BackgroundBalancer.Recover(_sys, s.LoweredProcesses, _logger);
                if (s.ClosedApps.Count > 0)
                    _logger.Info($"Modo Jogo: apps fechados naquela sessão (não reabertos agora): {string.Join(", ", s.ClosedApps.Select(System.IO.Path.GetFileName))}.");
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.Warn($"Modo Jogo: sessão gravada ilegível ({ex.Message}).");
        }
        if (!_dryRun) DeletePersisted();
    }

    /// <summary>O plano do app; senão Desempenho Máximo; senão Alto Desempenho. Nunca cria plano.</summary>
    public static string? PickPerformancePlan(IReadOnlyList<PowerScheme> plans) =>
        PowerPlanTweak.FindOurPlan(plans)
        ?? plans.FirstOrDefault(p => p.Guid.Equals(PowerPlanTweak.UltimateGuid, StringComparison.OrdinalIgnoreCase))?.Guid
        ?? plans.FirstOrDefault(p => p.Guid.Equals(PowerPlanTweak.HighPerformanceGuid, StringComparison.OrdinalIgnoreCase))?.Guid;

    private static string NameOf(IReadOnlyList<PowerScheme> plans, string guid) =>
        plans.FirstOrDefault(p => p.Guid.Equals(guid, StringComparison.OrdinalIgnoreCase))?.Name ?? guid;

    private void Persist(GameModeSession s)
    {
        if (_dryRun) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_sessionFile)!);
            File.WriteAllText(_sessionFile, JsonSerializer.Serialize(s));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Warn($"Modo Jogo: não foi possível gravar a sessão ({ex.Message}).");
        }
    }

    private void DeletePersisted()
    {
        try { if (File.Exists(_sessionFile)) File.Delete(_sessionFile); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        if (_timer is null && Session is null) return;
        try { StopAsync().Wait(TimeSpan.FromSeconds(15)); }
        catch (AggregateException) { }
    }
}

/// <summary>Modo Jogo no Windows real: processos, powercfg (via Shell, com ArgumentList), reabrir sem elevação.</summary>
public sealed class RealGameModeSystem(Shell shell, MemoryCleanerService memory, Logger logger) : IGameModeSystem
{
    public IReadOnlyList<RunningApp> ListProcesses()
    {
        var list = new List<RunningApp>();
        int session = Process.GetCurrentProcess().SessionId;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.SessionId != session) continue;
                    string? path = null;
                    try { path = p.MainModule?.FileName; }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                    list.Add(new RunningApp(p.Id, p.ProcessName + ".exe", path, p.MainWindowHandle != IntPtr.Zero));
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        return list;
    }

    public bool CloseGracefully(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.CloseMainWindow();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    public bool Reopen(string path) => File.Exists(path) && UnelevatedLauncher.Start(path, logger.Info) is not null;

    public async Task<IReadOnlyList<PowerScheme>> ListPlansAsync()
    {
        var r = await shell.RunAsync("powercfg.exe", ["/list"]).ConfigureAwait(false);
        return r.Success ? PowerCfgParser.ParseList(r.StdOut) : [];
    }

    public async Task<bool> SetActivePlanAsync(string guid) =>
        (await shell.RunMutatingAsync("Modo Jogo: ativar plano de energia", "powercfg.exe", ["/setactive", guid]).ConfigureAwait(false)).Success;

    public bool OnBattery => System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;

    public Task FreeRamAsync() => memory.CleanAsync();

    public IReadOnlyList<ProcessCpuSample> SampleCpu()
    {
        var list = new List<ProcessCpuSample>();
        int session = Process.GetCurrentProcess().SessionId;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.SessionId != session) continue; // serviços (sessão 0) nunca entram
                    list.Add(new ProcessCpuSample(p.Id, p.ProcessName + ".exe", p.StartTime.ToUniversalTime(), p.TotalProcessorTime, p.PriorityClass));
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            }
        }
        return list;
    }

    public MemoryLists? ReadMemoryLists() => StandbyMemoryNative.Read();

    public bool PurgeStandby() => StandbyMemoryNative.Purge();

    public bool TrySetPriority(int pid, DateTime startTimeUtc, ProcessPriorityClass priority)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.StartTime.ToUniversalTime() != startTimeUtc) return false; // o PID foi reaproveitado por outro processo
            p.PriorityClass = priority;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            logger.Warn($"Prioridade: o Windows não deixou trocar a prioridade do processo {pid} ({ex.Message}).");
            return false;
        }
    }
}
