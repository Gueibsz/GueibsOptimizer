using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

public sealed record ReservedStorageResult(bool Success, bool Simulated, string Message);

/// <summary>
/// 16.5: armazenamento reservado (espaço que o Windows separa para atualizações). O estado só é lido pelo DISM
/// (/Get-ReservedStorageState), porque não há valor de registro documentado. Desligar ou religar guarda o estado
/// anterior para o desfazer da Restauração (IUndoProvider).
/// </summary>
public sealed class ReservedStorageService(TweakContext ctx) : IUndoProvider
{
    public const string UndoId = "reserved-storage";
    public const string FileName = "DISM.exe";
    public static readonly IReadOnlyList<string> GetArgs = ["/Online", "/Get-ReservedStorageState"];

    public static IReadOnlyList<string> SetArgs(bool enabled) =>
        ["/Online", "/Set-ReservedStorageState", enabled ? "/State:Enabled" : "/State:Disabled"];

    public static string Display(IReadOnlyList<string> args) => "DISM " + string.Join(" ", args);

    /// <summary>
    /// Lê o estado na saída do DISM, que segue o idioma do Windows. As palavras de "desligado" são testadas antes,
    /// porque "habilitado" está dentro de "desabilitado". Nulo quando nenhuma linha diz o estado.
    /// </summary>
    public static bool? ParseState(string output)
    {
        string[] off = ["disabled", "desabilitado", "deshabilitado", "desativado", "desactivado"];
        string[] on = ["enabled", "habilitado", "ativado", "activado"];
        foreach (var raw in output.Replace("\0", string.Empty).Split('\n'))
        {
            var line = raw.Trim().ToLowerInvariant();
            if (!line.Contains("reserv") && !line.Contains("state") && !line.Contains("estado")) continue;
            if (off.Any(line.Contains)) return false;
            if (on.Any(line.Contains)) return true;
        }
        return null;
    }

    public static string StateText(bool? state) => state switch
    {
        true => "Armazenamento reservado: ligado",
        false => "Armazenamento reservado: desligado",
        _ => "Armazenamento reservado: estado não informado pelo DISM"
    };

    public async Task<bool?> ReadAsync()
    {
        var r = await ctx.Shell.RunAsync(FileName, GetArgs, TimeSpan.FromMinutes(2)).ConfigureAwait(false);
        if (!r.Success)
        {
            ctx.Logger.Warn($"{Display(GetArgs)} falhou (código {r.ExitCode}).");
            return null;
        }
        return ParseState(r.StdOut);
    }

    /// <summary>Liga ou desliga. "previous" é o estado lido antes; só ele vai para o desfazer, e só na primeira mudança.</summary>
    public async Task<ReservedStorageResult> SetAsync(bool enabled, bool? previous, bool recordUndo = true)
    {
        var args = SetArgs(enabled);
        var r = await ctx.Shell.RunMutatingAsync(enabled ? "Religar o armazenamento reservado" : "Desligar o armazenamento reservado",
            FileName, args, TimeSpan.FromMinutes(10)).ConfigureAwait(false);
        if (r.Simulated)
            return new(true, true, enabled ? "Simulação: o armazenamento reservado seria religado." : "Simulação: o armazenamento reservado seria desligado.");
        if (!r.Success)
        {
            ctx.Logger.Warn($"{Display(args)} falhou (código {r.ExitCode}): {r.StdOut.Trim()} {r.StdErr.Trim()}");
            return new(false, false, $"O DISM recusou a mudança (código {r.ExitCode}). Isso acontece quando há uma atualização em andamento; tente depois de reiniciar.");
        }
        if (recordUndo && previous is { } before && before != enabled && ctx.Backup.ForTweak(UndoId).Count == 0)
            ctx.SaveCustomBackup(UndoId, "previous-enabled", before.ToString(), enabled ? "Armazenamento reservado religado" : "Armazenamento reservado desligado");
        ctx.Logger.Info($"{Display(args)}: concluído.");
        return new(true, false, enabled ? "Armazenamento reservado religado." : "Armazenamento reservado desligado.");
    }

    public bool CanUndo(string id) => id == UndoId;

    public string DisplayName(string id) => "Armazenamento reservado do Windows";

    public async Task UndoAsync(string id)
    {
        var previous = ctx.Backup.ForTweak(id).FirstOrDefault(b => b.CustomKey == "previous-enabled")?.CustomValue;
        if (previous is null) return;
        var r = await SetAsync(previous == bool.TrueString, null, recordUndo: false).ConfigureAwait(false);
        if (r.Success && !r.Simulated) ctx.Backup.RemoveTweak(id);
    }
}
