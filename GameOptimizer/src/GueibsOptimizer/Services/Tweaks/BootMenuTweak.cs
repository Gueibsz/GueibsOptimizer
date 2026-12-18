using GueibsOptimizer.Core;
using GueibsOptimizer.Models;

namespace GueibsOptimizer.Services.Tweaks;

/// <summary>
/// 16.6: menu de inicialização avançada pelo F8 (bootmenupolicy legacy) na entrada padrão do BCD.
/// O estado real é lido da cópia do BCD que o Windows monta no registro (HKLM\BCD00000000, só com administrador):
/// o gerenciador de inicialização aponta a entrada padrão (elemento 23000003) e a política fica no elemento 250000C2
/// (0 = legacy, 1 = standard; ausente = standard, o padrão do Windows). A mudança é feita pelo bcdedit, e o desfazer
/// volta ao estado lido antes, inclusive apagando o valor quando ele não existia.
/// </summary>
public sealed class BootMenuTweak(TweakContext ctx) : ITweak
{
    public const string BootManager = @"BCD00000000\Objects\{9dea862c-5cdd-4e70-acc1-f32b344d4795}\Elements\23000003";
    public const string PolicyElement = "250000C2";
    public const string BackupKey = "bootmenupolicy";
    public static readonly string[] ApplyArgs = ["/set", "{default}", "bootmenupolicy", "legacy"];
    public static readonly string[] StandardArgs = ["/set", "{default}", "bootmenupolicy", "standard"];
    public static readonly string[] DeleteArgs = ["/deletevalue", "{default}", "bootmenupolicy"];

    public string Id => "windows.boot-menu-f8";
    public string Name => "Menu de recuperação com F8 ao ligar";
    public string Description => "Volta a abrir as opções avançadas de inicialização (Modo de Segurança, reparo) ao apertar F8 logo que o PC liga.";
    public TweakCategory Category => TweakCategory.Windows;
    public TweakRisk Risk => TweakRisk.Medium;
    public int Points => 0;
    public bool InBoost => false;
    public string? Notice => "Mexe na configuração de inicialização (BCD). A inicialização fica uns instantes mais lenta, porque o Windows espera o F8. Em PCs com inicialização rápida ou teclado USB lento o F8 pode não ser percebido.";

    /// <summary>GUID da entrada padrão do BCD; nulo sem acesso ao BCD.</summary>
    public string? DefaultEntry() => ctx.Registry.Read(RegHive.LocalMachine, BootManager, "Element")?.Text is { Length: > 0 } g ? g : null;

    private static string PolicyPath(string entry) => $@"BCD00000000\Objects\{entry}\Elements\{PolicyElement}";

    /// <summary>"legacy", "standard" ou "absent" (sem valor: o Windows usa standard). Nulo sem acesso ao BCD.</summary>
    public string? ReadPolicy()
    {
        if (DefaultEntry() is not { } entry) return null;
        var v = ctx.Registry.Read(RegHive.LocalMachine, PolicyPath(entry), "Element");
        if (v?.Base64 is not { } b64) return "absent";
        var bytes = Convert.FromBase64String(b64);
        return bytes.Length > 0 && bytes.All(x => x == 0) ? "legacy" : "standard";
    }

    public bool IsApplicable() => ReadPolicy() is not null;

    public bool IsApplied() => ReadPolicy() == "legacy";

    public async Task ApplyAsync()
    {
        var before = ReadPolicy() ?? throw new InvalidOperationException("Não foi possível ler a configuração de inicialização (BCD).");
        if (before == "legacy") return;
        var r = await ctx.Shell.RunMutatingAsync($"{Name}: bcdedit {string.Join(' ', ApplyArgs)}", "bcdedit.exe", ApplyArgs).ConfigureAwait(false);
        if (!r.Success) throw new InvalidOperationException($"O bcdedit falhou (código {r.ExitCode}).");
        if (!r.Simulated) ctx.SaveCustomBackup(Id, BackupKey, before, $"Política do menu de inicialização estava: {before}");
    }

    public async Task RevertAsync()
    {
        var before = ctx.Backup.ForTweak(Id).FirstOrDefault(b => b.CustomKey == BackupKey)?.CustomValue ?? "standard";
        if (before == "legacy") { if (!ctx.DryRun) ctx.Backup.RemoveTweak(Id); return; }
        var args = before == "absent" ? DeleteArgs : StandardArgs;
        var r = await ctx.Shell.RunMutatingAsync($"Desfazer {Name}: bcdedit {string.Join(' ', args)}", "bcdedit.exe", args).ConfigureAwait(false);
        if (!r.Success) throw new InvalidOperationException($"O bcdedit falhou (código {r.ExitCode}).");
        if (!ctx.DryRun) ctx.Backup.RemoveTweak(Id);
    }
}
