using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using Microsoft.Win32;

namespace GueibsOptimizer.Services.Tweaks;

/// <summary>
/// 3.3: "Otimizações para jogos em janela" (Configurações > Sistema > Tela > Elementos gráficos), Windows 11.
/// A Microsoft documenta o recurso, mas não o valor de registro. O formato foi conferido observando o próprio Windows
/// gravar ao trocar a opção em Configurações: texto (REG_SZ) DirectXUserGlobalSettings com "SwapEffectUpgradeEnable=1;"
/// ligado e "SwapEffectUpgradeEnable=0;" desligado. O mesmo texto guarda outras opções (AutoHDREnable,
/// VRROptimizeEnable...), então o ajuste troca só a sua parte e preserva o resto; o backup guarda o texto inteiro.
/// </summary>
public sealed class WindowedGamesTweak(TweakContext context) : RegistrySettingsTweak(context)
{
    public const string KeyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
    public const string ValueName = "DirectXUserGlobalSettings";
    public const string Entry = "SwapEffectUpgradeEnable";

    public override string Id => "gpu.windowed-games";
    public override string Name => "Otimizações para jogos em janela";
    public override string Description =>
        "Liga a opção do Windows 11 que troca a forma como jogos DirectX 10 e 11 em janela ou tela cheia sem bordas mostram os quadros, com menos atraso.";
    public override TweakCategory Category => TweakCategory.Gpu;
    public override TweakRisk Risk => TweakRisk.Low;
    public override int Points => 0;

    // O efeito depende do jogo (alguns relatam engasgo ao arrastar janelas): é uma opção, fora do Boost e da pontuação.
    public override bool InBoost => false;

    protected override IReadOnlyList<RegSetting> Settings { get; } =
        [RegSetting.String(RegHive.CurrentUser, KeyPath, ValueName, Entry + "=1;", null)];

    public override bool IsApplicable() => OsInfo.Supports(Id);

    private string? Current() => Context.Registry.Read(RegHive.CurrentUser, KeyPath, ValueName) is { Kind: RegistryValueKind.String } v ? v.Text : null;

    public override bool IsApplied() => EntryValue(Current(), Entry) == "1";

    public override Task ApplyAsync()
    {
        if (!IsApplied())
            Context.Registry.Set(Id, RegHive.CurrentUser, KeyPath, ValueName, RegistryValueData.String(WithEntry(Current(), Entry, "1")));
        return Task.CompletedTask;
    }

    public override Task RevertAsync()
    {
        if (Context.Registry.Restore(Id) > 0) return Task.CompletedTask;

        // Sem backup (ligado fora do app): tira só a parte deste ajuste, preservando o resto do texto.
        Context.Logger.Info($"{Name}: sem backup registrado; voltando ao padrão do Windows.");
        var rest = WithEntry(Current(), Entry, null);
        if (rest.Length == 0) Context.Registry.DeleteValue(Id, RegHive.CurrentUser, KeyPath, ValueName);
        else Context.Registry.Set(Id, RegHive.CurrentUser, KeyPath, ValueName, RegistryValueData.String(rest));
        if (!Context.DryRun) Context.Backup.RemoveTweak(Id);
        return Task.CompletedTask;
    }

    /// <summary>Valor de uma opção no texto "Chave=valor;Chave=valor;" (null se não existir).</summary>
    public static string? EntryValue(string? settings, string key)
    {
        foreach (var part in (settings ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq > 0 && part[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return part[(eq + 1)..].Trim();
        }
        return null;
    }

    /// <summary>Troca (ou remove, com valor null) uma opção, mantendo as outras na mesma ordem. Sempre termina com ";".</summary>
    public static string WithEntry(string? settings, string key, string? value)
    {
        var parts = new List<string>();
        bool found = false;
        foreach (var part in (settings ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq > 0 && part[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                if (!found && value is not null) parts.Add($"{key}={value}");
                found = true;
            }
            else if (part.Trim().Length > 0) parts.Add(part.Trim());
        }
        if (!found && value is not null) parts.Add($"{key}={value}");
        return parts.Count == 0 ? string.Empty : string.Join(";", parts) + ";";
    }
}
