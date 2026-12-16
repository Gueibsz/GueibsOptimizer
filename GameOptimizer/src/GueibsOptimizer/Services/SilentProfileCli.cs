using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Models;

namespace GueibsOptimizer.Services;

/// <summary>Códigos de saída de --apply-profile (para scripts).</summary>
public static class SilentExit
{
    public const int Ok = 0;
    public const int SomeFailed = 1;
    public const int ProfileNotFound = 2;
    public const int NotAdmin = 3;
    public const int RestorePointFailed = 4;
}

/// <summary>
/// --apply-profile &lt;nome ou arquivo.gopro&gt; [--dry-run] [--no-restore-point]: aplica um perfil sem abrir a janela.
/// O perfil é o estado desejado, igual à tela Perfis: aplica o que falta e desfaz o que não faz parte dele.
/// Arquivo .gopro passa pela mesma validação da importação (schema fechado, só ids conhecidos). Antes de mudar
/// algo cria um ponto de restauração; se ele falhar, para (código 4), a não ser com --no-restore-point.
/// Em simulação só mostra o plano.
/// </summary>
public sealed class SilentProfileCli(ProfileService profiles, TweakRegistry registry, ScoreService score,
    IRestorePointService restorePoints, Logger logger, TextWriter output, bool dryRun)
{
    public async Task<int> RunAsync(string target, bool createRestorePoint)
    {
        var profile = Resolve(target);
        if (profile is null) return SilentExit.ProfileNotFound;

        var states = await score.EvaluateAsync(registry.All).ConfigureAwait(false);
        var plan = ProfileService.Plan(profile, states.States);
        output.WriteLine($"Perfil \"{profile.Name}\"{(dryRun ? " (simulação: nada será alterado)" : string.Empty)}");
        output.WriteLine(plan.Describe());
        if (plan.ToApply.Count + plan.ToRevert.Count == 0) return SilentExit.Ok;
        if (dryRun)
        {
            output.WriteLine($"Simulação: {plan.ToApply.Count} ajuste(s) seriam aplicados e {plan.ToRevert.Count} desfeitos.");
            return SilentExit.Ok;
        }

        if (createRestorePoint)
        {
            output.WriteLine("Criando ponto de restauração...");
            var rp = await restorePoints.CreateAsync($"Gueibs Optimizer - perfil {profile.Name}").ConfigureAwait(false);
            if (!rp.Success)
            {
                output.WriteLine($"Ponto de restauração não foi criado: {rp.Message}");
                output.WriteLine("Nada foi alterado. Para seguir sem ponto de restauração, use --no-restore-point.");
                logger.Warn($"--apply-profile parado: ponto de restauração falhou ({rp.Message}).");
                return SilentExit.RestorePointFailed;
            }
        }

        var errors = await ProfileService.ExecuteAsync(plan, logger, new LineProgress(output)).ConfigureAwait(false);
        foreach (var e in errors) output.WriteLine($"Falha: {e}");
        output.WriteLine(errors.Count == 0
            ? $"Perfil \"{profile.Name}\" aplicado."
            : $"Perfil aplicado com {errors.Count} falha(s). Detalhes no log.");
        logger.Info($"--apply-profile \"{profile.Name}\": {plan.ToApply.Count} aplicados, {plan.ToRevert.Count} desfeitos, {errors.Count} falha(s).");
        return errors.Count == 0 ? SilentExit.Ok : SilentExit.SomeFailed;
    }

    /// <summary>Arquivo .gopro existente (validado) ou nome de um perfil da lista (sem diferenciar maiúsculas).</summary>
    public Profile? Resolve(string target)
    {
        target = target.Trim().Trim('"');
        if (target.EndsWith(ProfileService.Extension, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
        {
            var v = profiles.Validate(target);
            if (v.IsValid) return v.Profile;
            output.WriteLine($"Arquivo de perfil recusado: {target}");
            foreach (var e in v.Errors) output.WriteLine($"  • {e}");
            return null;
        }
        var all = profiles.List();
        var found = all.FirstOrDefault(p => string.Equals(p.Name, target, StringComparison.OrdinalIgnoreCase));
        if (found is not null) return found;
        output.WriteLine(target.Length == 0 ? "Informe o perfil: --apply-profile <nome ou arquivo.gopro>" : $"Perfil não encontrado: {target}");
        output.WriteLine("Perfis disponíveis: " + string.Join(", ", all.Select(p => $"\"{p.Name}\"")));
        return null;
    }
}

/// <summary>Progresso síncrono: as linhas saem na ordem (Progress&lt;T&gt; posta em outra thread).</summary>
file sealed class LineProgress(TextWriter output) : IProgress<string>
{
    public void Report(string value) => output.WriteLine(value);
}
