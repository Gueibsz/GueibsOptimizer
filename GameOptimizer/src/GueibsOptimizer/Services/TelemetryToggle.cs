using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services.Tweaks;

namespace GueibsOptimizer.Services;

/// <summary>Estado do interruptor único "Telemetria" (Fase 12).</summary>
public enum TelemetryToggleState
{
    /// <summary>Nenhum dos três ajustes aplicado (vermelho).</summary>
    On,
    /// <summary>Só parte aplicada (amarelo).</summary>
    Partial,
    /// <summary>Política, serviços e tarefas aplicados (verde).</summary>
    Off,
    /// <summary>Nenhum dos três existe neste Windows.</summary>
    NotApplicable
}

/// <summary>Uma parte do interruptor: aplicável e quanto dela está aplicado (0 a 1; tarefas contam uma a uma).</summary>
public readonly record struct TelemetryPart(bool Applicable, double AppliedFraction);

/// <summary>
/// Agrupa os três ITweaks de telemetria (política, serviços e tarefas agendadas) num interruptor.
/// Cada um continua disponível sozinho na página de ajustes.
/// </summary>
public static class TelemetryToggle
{
    public static readonly IReadOnlyList<string> TweakIds =
        ["privacy.telemetry-policy", "privacy.telemetry-services", TelemetryTasksTweak.TweakId];

    public static TelemetryToggleState Compute(IEnumerable<TelemetryPart> parts)
    {
        var list = parts.Where(p => p.Applicable).ToList();
        if (list.Count == 0) return TelemetryToggleState.NotApplicable;
        if (list.All(p => p.AppliedFraction >= 1)) return TelemetryToggleState.Off;
        if (list.All(p => p.AppliedFraction <= 0)) return TelemetryToggleState.On;
        return TelemetryToggleState.Partial;
    }

    /// <summary>Texto do estado (chave em português, traduzida pelo Tr).</summary>
    public static string Text(TelemetryToggleState state) => state switch
    {
        TelemetryToggleState.On => "Ligada",
        TelemetryToggleState.Partial => "Parcial",
        TelemetryToggleState.Off => "Desabilitada",
        _ => "Não aplicável"
    };

    /// <summary>"N de M tarefas de telemetria desativadas" (só conta as que existem).</summary>
    public static (int Disabled, int Existing) CountTasks(IEnumerable<TelemetryTaskState> states)
    {
        var existing = states.Where(s => s.Exists).ToList();
        return (existing.Count(s => s.Enabled == false), existing.Count);
    }
}

/// <summary>Aplica ou desfaz os três ajustes juntos. Antes de aplicar, cria ponto de restauração.</summary>
public sealed class TelemetryToggleService(TweakRegistry registry, IRestorePointService restorePoints, Logger logger, bool dryRun)
{
    public IReadOnlyList<ITweak> Tweaks { get; } =
        TelemetryToggle.TweakIds.Select(id => registry.All.FirstOrDefault(t => t.Id == id)).OfType<ITweak>().ToList();

    public TelemetryTasksTweak? TasksTweak => Tweaks.OfType<TelemetryTasksTweak>().FirstOrDefault();

    public bool DryRun => dryRun;

    public sealed record Reading(TelemetryToggleState State, IReadOnlyList<TelemetryTaskState> Tasks);

    /// <summary>Lê o estado real dos três (não use na thread da interface: consulta registro e Agendador).</summary>
    public Reading Read()
    {
        var tasks = TasksTweak?.ReadStates() ?? [];
        var parts = Tweaks.Select(t =>
        {
            try
            {
                bool applicable = t.IsApplicable();
                if (!applicable) return new TelemetryPart(false, 0);
                if (t is TelemetryTasksTweak)
                {
                    var (disabled, existing) = TelemetryToggle.CountTasks(tasks);
                    return new TelemetryPart(true, existing == 0 ? 0 : (double)disabled / existing);
                }
                return new TelemetryPart(true, t.IsApplied() ? 1 : 0);
            }
            catch (Exception ex)
            {
                logger.Error($"Não foi possível ler o estado de \"{t.Name}\"", ex);
                return new TelemetryPart(true, 0);
            }
        }).ToList();
        return new Reading(TelemetryToggle.Compute(parts), tasks);
    }

    /// <summary>Desativa a telemetria (aplica os três). Retorna os erros (vazio = tudo certo) ou null se o usuário cancelou.</summary>
    public async Task<IReadOnlyList<string>?> DisableAsync(Func<RestorePointResult, Task<bool>> confirmWithoutRestorePoint, CancellationToken ct = default)
    {
        var rp = await restorePoints.CreateAsync("Gueibs Optimizer - antes de desativar a telemetria", ct).ConfigureAwait(false);
        if (!rp.Success && !await confirmWithoutRestorePoint(rp).ConfigureAwait(false))
        {
            logger.Warn("Telemetria: cancelado pelo usuário (sem ponto de restauração).");
            return null;
        }
        var errors = new List<string>();
        foreach (var t in Tweaks)
        {
            try
            {
                if (!t.IsApplicable()) continue;
                // As tarefas sempre passam pelo Apply: ele também lista cada uma no --dry-run.
                if (t is not TelemetryTasksTweak && t.IsApplied()) continue;
                await t.ApplyAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.Error($"Falha ao aplicar \"{t.Name}\"", ex);
                errors.Add($"{t.Name}: {ex.Message}");
            }
        }
        logger.Info(dryRun ? "Telemetria: simulação concluída (nada foi alterado)." : "Telemetria: política, serviços e tarefas aplicados.");
        return errors;
    }

    /// <summary>Volta a telemetria ao que era antes (desfaz os três pelo backup).</summary>
    public async Task<IReadOnlyList<string>> EnableAsync()
    {
        var errors = new List<string>();
        foreach (var t in Tweaks)
        {
            try
            {
                if (!t.IsApplicable()) continue;
                await t.RevertAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.Error($"Falha ao desfazer \"{t.Name}\"", ex);
                errors.Add($"{t.Name}: {ex.Message}");
            }
        }
        logger.Info(dryRun ? "Telemetria: simulação do desfazer concluída (nada foi alterado)." : "Telemetria: ajustes desfeitos.");
        return errors;
    }
}
