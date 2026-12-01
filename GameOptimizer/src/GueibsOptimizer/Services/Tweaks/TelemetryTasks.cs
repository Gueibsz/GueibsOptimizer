using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using GueibsOptimizer.Core;
using GueibsOptimizer.Models;

namespace GueibsOptimizer.Services.Tweaks;

/// <summary>Uma tarefa agendada da allowlist de telemetria (Data/telemetry-tasks.json).</summary>
public sealed record TelemetryTaskDefinition(string Folder, string Name, string Description)
{
    public string FullPath => $@"{Folder}\{Name}";
}

/// <summary>Arquivo inválido: nada é carregado (nada é aplicado "pela metade").</summary>
public sealed class TelemetryTasksValidationException(IReadOnlyList<string> errors)
    : Exception("telemetry-tasks.json inválido: " + string.Join("; ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>
/// Lê e valida Data/telemetry-tasks.json. Schema fechado (campo desconhecido recusa o arquivo, BUG-038),
/// só as três pastas permitidas, sem duplicados e com descrição.
/// </summary>
public static partial class TelemetryTasksLoader
{
    /// <summary>As únicas pastas aceitas. Windows Update, Defender, BitLocker, backup, energia e hora nunca entram.</summary>
    public static readonly IReadOnlyList<string> AllowedFolders =
    [
        @"\Microsoft\Windows\Customer Experience Improvement Program",
        @"\Microsoft\Windows\Application Experience",
        @"\Microsoft\Windows\Diagnosis"
    ];

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 _.\-]*$")]
    private static partial Regex TaskNameRegex();

    private sealed class FileModel
    {
        [JsonRequired] public int Version { get; set; }
        public string? Notes { get; set; }
        [JsonRequired] public List<TaskModel> Tasks { get; set; } = [];
    }

    private sealed class TaskModel
    {
        [JsonRequired] public string Folder { get; set; } = string.Empty;
        [JsonRequired] public string Name { get; set; } = string.Empty;
        [JsonRequired] public string Description { get; set; } = string.Empty;
    }

    public static IReadOnlyList<TelemetryTaskDefinition> Parse(string json)
    {
        FileModel? file;
        try { file = JsonSerializer.Deserialize<FileModel>(json, Options); }
        catch (JsonException ex) { throw new TelemetryTasksValidationException([$"JSON inválido: {ex.Message}"]); }
        if (file is null) throw new TelemetryTasksValidationException(["arquivo vazio"]);

        var errors = new List<string>();
        if (file.Version != 1) errors.Add($"versão {file.Version} não suportada");
        if (file.Tasks.Count == 0) errors.Add("nenhuma tarefa");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in file.Tasks)
        {
            if (!AllowedFolders.Contains(t.Folder, StringComparer.Ordinal))
                errors.Add($"pasta fora da allowlist '{t.Folder}'");
            if (!TaskNameRegex().IsMatch(t.Name ?? string.Empty))
                errors.Add($"nome de tarefa inválido '{t.Name}'");
            if (string.IsNullOrWhiteSpace(t.Description))
                errors.Add($"tarefa '{t.Name}' sem descrição");
            if (!seen.Add($@"{t.Folder}\{t.Name}"))
                errors.Add($"tarefa duplicada '{t.Folder}\\{t.Name}'");
        }
        if (errors.Count > 0) throw new TelemetryTasksValidationException(errors);
        return file.Tasks.Select(t => new TelemetryTaskDefinition(t.Folder, t.Name, t.Description)).ToList();
    }

    private static IReadOnlyList<TelemetryTaskDefinition>? _default;

    /// <summary>A lista embutida no app.</summary>
    public static IReadOnlyList<TelemetryTaskDefinition> Default => _default ??= LoadEmbedded();

    private static IReadOnlyList<TelemetryTaskDefinition> LoadEmbedded()
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames().First(n => n.EndsWith(".Data.telemetry-tasks.json", StringComparison.OrdinalIgnoreCase));
        using var stream = asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }
}

/// <summary>Estado de uma tarefa na hora da leitura (para o detalhe na tela).</summary>
public sealed record TelemetryTaskState(TelemetryTaskDefinition Task, bool? Enabled, bool? OriginalEnabled, bool Protected)
{
    public bool Exists => Enabled is not null;
}

/// <summary>
/// Fase 12: desativa (nunca exclui) as tarefas agendadas de telemetria da allowlist. Guarda o estado original de CADA
/// tarefa existente (habilitada ou desabilitada) e o Desfazer devolve exatamente esse estado. Tarefa inexistente =
/// não aplicável; acesso negado = "protegida pelo Windows" (registrado no log, sem tentar elevar ou mudar permissões).
/// O Id antigo (privacy.compat-tasks) foi mantido para não perder backups e perfis já salvos.
/// </summary>
public sealed class TelemetryTasksTweak(TweakContext ctx, IReadOnlyList<TelemetryTaskDefinition>? tasks = null)
    : ITweak, ILeveledTweak, IDriftAware
{
    public const string TweakId = "privacy.compat-tasks";
    private const string Prefix = "task:";
    private const string EnabledText = "habilitada";
    private const string DisabledText = "desabilitada";

    private readonly IReadOnlyList<TelemetryTaskDefinition> _tasks = tasks ?? TelemetryTasksLoader.Default;
    private readonly HashSet<string> _protected = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Tarefas da lista embutida (usado pelo --selftest para ler o estado bruto).</summary>
    public static IReadOnlyList<(string Folder, string Name)> TaskList =>
        TelemetryTasksLoader.Default.Select(t => (t.Folder, t.Name)).ToList();

    public IReadOnlyList<TelemetryTaskDefinition> Tasks => _tasks;

    public string Id => TweakId;
    public string Name => "Telemetria: tarefas agendadas";
    public string Description =>
        "Desativa, sem excluir, uma lista fechada de tarefas agendadas de telemetria e diagnóstico do Windows (só as que existirem neste PC).";
    public TweakCategory Category => TweakCategory.Privacy;
    public TweakRisk Risk => TweakRisk.Low;
    public PerformanceLevel Level => PerformanceLevel.Medio;
    public int Points => 4;
    public string? Notice => null;

    public static string StateText(bool enabled) => enabled ? EnabledText : DisabledText;

    private BackupEntry? BackupOf(TelemetryTaskDefinition t) =>
        ctx.Backup.ForTweak(Id).LastOrDefault(b => b.Kind == BackupKind.Custom &&
            string.Equals(b.CustomKey, Prefix + t.FullPath, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<TelemetryTaskState> ReadStates() =>
        _tasks.Select(t =>
        {
            var b = BackupOf(t);
            bool? original = b is null ? null : b.CustomValue == EnabledText;
            return new TelemetryTaskState(t, ctx.Tasks.IsEnabled(t.Folder, t.Name), original, _protected.Contains(t.FullPath));
        }).ToList();

    public bool IsApplicable() => _tasks.Any(t => ctx.Tasks.IsEnabled(t.Folder, t.Name) is not null);

    /// <summary>Aplicado só quando TODAS as tarefas existentes da lista estão desabilitadas (estado real).</summary>
    public bool IsApplied()
    {
        var existing = _tasks.Select(t => ctx.Tasks.IsEnabled(t.Folder, t.Name)).Where(s => s is not null).ToList();
        return existing.Count > 0 && existing.All(s => s == false);
    }

    /// <summary>"Desviado": alguma tarefa que o app desativou voltou a ficar habilitada (ex.: depois de uma atualização grande).</summary>
    public bool WasAppliedByApp => _tasks.Any(t => BackupOf(t) is not null && ctx.Tasks.IsEnabled(t.Folder, t.Name) == true);

    public Task ApplyAsync()
    {
        var failures = new List<string>();
        foreach (var t in _tasks)
        {
            string full = t.FullPath;
            var current = ctx.Tasks.IsEnabled(t.Folder, t.Name);
            if (current is not { } enabled)
            {
                ctx.Logger.Info($"Tarefa {full}: não existe neste Windows (não aplicável).");
                continue;
            }
            if (ctx.DryRun)
            {
                ctx.Logger.Simulated(enabled
                    ? $"Tarefa {full} (atual: {EnabledText}) seria desativada"
                    : $"Tarefa {full} (atual: {DisabledText}) já está desativada; nada seria alterado");
                continue;
            }

            // Estado original de cada tarefa existente, uma vez só (Reaplicar não sobrescreve o original).
            bool newBackup = BackupOf(t) is null;
            if (newBackup) ctx.SaveCustomBackup(Id, Prefix + full, StateText(enabled), $"Tarefa {full} ({StateText(enabled)} antes)");
            if (!enabled) continue;

            switch (ctx.Tasks.TrySetEnabled(t.Folder, t.Name, false))
            {
                case TaskWriteResult.Ok:
                    _protected.Remove(full);
                    ctx.Logger.Info($"Tarefa {full} desativada.");
                    break;
                case TaskWriteResult.AccessDenied:
                    _protected.Add(full);
                    ctx.Logger.Warn($"Tarefa {full}: protegida pelo Windows (acesso negado). Ficou como estava; o app não tenta contornar.");
                    if (newBackup) RemoveBackup(t);
                    break;
                case TaskWriteResult.NotFound:
                    ctx.Logger.Info($"Tarefa {full}: não existe mais (não aplicável).");
                    if (newBackup) RemoveBackup(t);
                    break;
                default:
                    failures.Add(full);
                    if (newBackup) RemoveBackup(t);
                    break;
            }
        }
        if (failures.Count > 0)
            throw new InvalidOperationException($"Não foi possível desativar: {string.Join(", ", failures)}.");
        return Task.CompletedTask;
    }

    /// <summary>Devolve cada tarefa ao estado guardado. Sem backup, nada é mudado (o app não inventa um estado "padrão").</summary>
    public Task RevertAsync()
    {
        var entries = _tasks.Select(t => (Task: t, Backup: BackupOf(t))).Where(x => x.Backup is not null).ToList();
        if (entries.Count == 0)
        {
            ctx.Logger.Info("Telemetria: tarefas agendadas: nada a desfazer (nenhum estado guardado pelo app).");
            return Task.CompletedTask;
        }
        foreach (var (t, b) in entries)
        {
            bool original = b!.CustomValue == EnabledText;
            if (ctx.DryRun)
            {
                ctx.Logger.Simulated($"Tarefa {t.FullPath} voltaria a ficar {StateText(original)}");
                continue;
            }
            var current = ctx.Tasks.IsEnabled(t.Folder, t.Name);
            if (current is null || current == original) continue;
            var r = ctx.Tasks.TrySetEnabled(t.Folder, t.Name, original);
            if (r == TaskWriteResult.Ok) ctx.Logger.Info($"Tarefa {t.FullPath} voltou a ficar {StateText(original)}.");
            else ctx.Logger.Warn($"Não foi possível devolver a tarefa {t.FullPath} ao estado {StateText(original)} ({r}).");
        }
        if (!ctx.DryRun) ctx.Backup.RemoveTweak(Id);
        return Task.CompletedTask;
    }

    /// <summary>Botão "Reativar esta tarefa": habilita só ela e esquece o estado guardado dela.</summary>
    public TaskWriteResult Reenable(TelemetryTaskDefinition t)
    {
        if (ctx.DryRun)
        {
            ctx.Logger.Simulated($"Tarefa {t.FullPath} seria reativada");
            return TaskWriteResult.Ok;
        }
        var r = ctx.Tasks.TrySetEnabled(t.Folder, t.Name, true);
        if (r == TaskWriteResult.Ok)
        {
            RemoveBackup(t);
            _protected.Remove(t.FullPath);
            ctx.Logger.Info($"Tarefa {t.FullPath} reativada.");
        }
        else ctx.Logger.Warn($"Não foi possível reativar a tarefa {t.FullPath} ({r}).");
        return r;
    }

    private void RemoveBackup(TelemetryTaskDefinition t)
    {
        if (BackupOf(t) is { } b) ctx.Backup.Remove([b.Id]);
    }
}
