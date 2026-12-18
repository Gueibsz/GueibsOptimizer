using GueibsOptimizer.Core;
using GueibsOptimizer.Models;

namespace GueibsOptimizer.Services.Tweaks;

/// <summary>
/// Fase 17: ajustes da página "Por sua conta". O dono do app decidiu em 2026-12-18 liberar estes itens, que antes eram
/// recusados pelas regras (remover o Edge, desligar o Windows Update de vez, desligar o BitLocker...). Todos são risco
/// Alto, ficam fora do Boost, dos níveis, da pontuação e da Otimização Completa, e só aparecem nessa página.
/// </summary>
public static class OwnRisk
{
    public const string Prefix = "risco.";

    public static bool IsOwnRisk(ITweak t) => IsOwnRisk(t.Id);

    public static bool IsOwnRisk(string id) => id.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Lista fechada: qualquer ajuste "risco." fora dela é erro (Bateria/GuardaSegurancaTests).</summary>
    public static readonly string[] Ids =
    [
        "risco.windows-update-off", "risco.svchost-split", "risco.teredo-off", "risco.ssh-server", "risco.edge-remove", "risco.bitlocker-off"
    ];
}

/// <summary>Leitura lenta (PowerShell, netsh) guardada por alguns segundos para a pontuação não travar.</summary>
internal sealed class CachedRead(Func<string?> read)
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(15);
    private string? _value;
    private bool _has;
    private DateTime _at;

    public string? Value
    {
        get
        {
            if (_has && DateTime.UtcNow - _at < Ttl) return _value;
            _value = read();
            _has = true;
            _at = DateTime.UtcNow;
            return _value;
        }
    }

    public void Invalidate() => _has = false;
}

public sealed class WindowsUpdateOffTweak(TweakContext context) : RegistrySettingsTweak(context)
{
    public const string AuKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";

    public override string Id => "risco.windows-update-off";
    public override string Name => "Desligar o Windows Update";
    public override string Description =>
        "Desliga as atualizações automáticas pela política do Windows e desativa os serviços do Windows Update (wuauserv e UsoSvc).";
    public override TweakCategory Category => TweakCategory.Windows;
    public override TweakRisk Risk => TweakRisk.High;
    public override int Points => 0;
    public override bool InBoost => false;
    public override string? Notice =>
        "Sem atualizações, as correções de segurança param de chegar. O serviço de reparo do Windows (WaaSMedicSvc) pode religar o wuauserv; se isso acontecer, aplique de novo. Requer reinício.";

    protected override IReadOnlyList<RegSetting> Settings { get; } =
    [
        RegSetting.DWord(RegHive.LocalMachine, AuKey, "NoAutoUpdate", 1, null),
        RegSetting.DWord(RegHive.LocalMachine, AuKey, "AUOptions", 1, null),
        RegSetting.DWord(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\wuauserv", "Start", 4, 3),
        RegSetting.DWord(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\UsoSvc", "Start", 4, 2)
    ];
}

public sealed class SvcHostSplitTweak(TweakContext context) : RegistrySettingsTweak(context)
{
    /// <summary>Padrão do Windows: 3,5 GB em KB. Acima da RAM instalada, o Windows agrupa os serviços em menos svchost.</summary>
    public const uint WindowsDefault = 3670016;
    public const uint Grouped = uint.MaxValue;

    public override string Id => "risco.svchost-split";
    public override string Name => "Agrupar os serviços em menos processos svchost";
    public override string Description =>
        "Faz o Windows juntar vários serviços no mesmo processo svchost, em vez de um processo por serviço. Aparecem menos processos no Gerenciador de Tarefas.";
    public override TweakCategory Category => TweakCategory.Windows;
    public override TweakRisk Risk => TweakRisk.High;
    public override int Points => 0;
    public override bool InBoost => false;
    public override string? Notice =>
        "Não há ganho de FPS medido. Se um serviço travar, ele derruba os outros do mesmo processo. Requer reinício.";

    protected override IReadOnlyList<RegSetting> Settings { get; } =
    [
        RegSetting.DWord(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB", Grouped, WindowsDefault)
    ];
}

/// <summary>Teredo (túnel IPv6 do Windows) pelo netsh. O tipo anterior volta no desfazer.</summary>
public sealed class TeredoOffTweak : ITweak
{
    public static readonly string[] ShowArgs = ["interface", "teredo", "show", "state"];
    public static readonly string[] Types = ["disabled", "client", "enterpriseclient", "natawareclient", "server", "default"];
    public const string BackupKey = "teredo-type";

    private readonly TweakContext _ctx;
    private readonly CachedRead _type;

    public TeredoOffTweak(TweakContext ctx)
    {
        _ctx = ctx;
        _type = new CachedRead(ReadType);
    }

    public static IReadOnlyList<string> SetArgs(string type) => ["interface", "teredo", "set", "state", $"type={type}"];

    public string Id => "risco.teredo-off";
    public string Name => "Desligar o Teredo";
    public string Description => "Desliga o Teredo, o túnel IPv6 que o Windows usa quando a rede não tem IPv6.";
    public TweakCategory Category => TweakCategory.Windows;
    public TweakRisk Risk => TweakRisk.High;
    public int Points => 0;
    public bool InBoost => false;
    public string? Notice =>
        "O app Xbox passa a mostrar \"Teredo não qualificado\": o chat de grupo do Xbox e o NAT de alguns jogos podem falhar.";

    /// <summary>Tipo do Teredo na saída do netsh: a primeira linha "rótulo : valor" com um tipo conhecido.</summary>
    public static string? ParseType(string output)
    {
        foreach (var raw in output.Replace("\0", string.Empty).Split('\n'))
        {
            int i = raw.IndexOf(':');
            if (i < 0) continue;
            var value = raw[(i + 1)..].Trim().ToLowerInvariant();
            if (Types.Contains(value)) return value;
        }
        return null;
    }

    private string? ReadType()
    {
        var r = _ctx.Shell.RunAsync("netsh.exe", ShowArgs, TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
        return r.Success ? ParseType(r.StdOut) : null;
    }

    public bool IsApplicable() => _type.Value is not null;

    public bool IsApplied() => _type.Value == "disabled";

    public async Task ApplyAsync()
    {
        var before = _type.Value ?? throw new InvalidOperationException("Não foi possível ler o estado do Teredo (netsh).");
        if (before == "disabled") return;
        var r = await _ctx.Shell.RunMutatingAsync($"{Name}: netsh {string.Join(' ', SetArgs("disabled"))}", "netsh.exe", SetArgs("disabled")).ConfigureAwait(false);
        _type.Invalidate();
        if (!r.Success) throw new InvalidOperationException($"O netsh falhou (código {r.ExitCode}).");
        if (!r.Simulated) _ctx.SaveCustomBackup(Id, BackupKey, before, $"Teredo estava: {before}");
    }

    public async Task RevertAsync()
    {
        var before = _ctx.Backup.ForTweak(Id).FirstOrDefault(b => b.CustomKey == BackupKey)?.CustomValue ?? "default";
        if (!Types.Contains(before)) before = "default";
        var r = await _ctx.Shell.RunMutatingAsync($"Desfazer {Name}: netsh {string.Join(' ', SetArgs(before))}", "netsh.exe", SetArgs(before)).ConfigureAwait(false);
        _type.Invalidate();
        if (!r.Success) throw new InvalidOperationException($"O netsh falhou (código {r.ExitCode}).");
        if (!_ctx.DryRun) _ctx.Backup.RemoveTweak(Id);
    }
}

/// <summary>Servidor OpenSSH: recurso opcional do Windows + serviço sshd automático e iniciado.</summary>
public sealed class SshServerTweak : ITweak
{
    public const string BackupKey = "sshd-state";
    public const string FirewallRule = "OpenSSH-Server-In-TCP";

    public const string ReadScript =
        "$ProgressPreference = 'SilentlyContinue'\n" +
        "$c = Get-WindowsCapability -Online -Name 'OpenSSH.Server*' -ErrorAction SilentlyContinue | Select-Object -First 1\n" +
        "$s = Get-Service -Name sshd -ErrorAction SilentlyContinue\n" +
        "if ($c) { '{0}|{1}|{2}' -f $c.State, $s.StartType, $s.Status }";

    public const string ApplyScript =
        "$ProgressPreference = 'SilentlyContinue'\n" +
        "$c = Get-WindowsCapability -Online -Name 'OpenSSH.Server*' | Select-Object -First 1\n" +
        "if ([string]$c.State -ne 'Installed') { Add-WindowsCapability -Online -Name $c.Name | Out-Null }\n" +
        "Set-Service -Name sshd -StartupType 'Automatic'\n" +
        "Start-Service -Name sshd";

    public static string RevertScript(SshState before) => before.Installed
        ? "$ProgressPreference = 'SilentlyContinue'\n" +
          $"Set-Service -Name sshd -StartupType {Shell.PsQuote(before.StartType)}\n" +
          (before.Running ? "Start-Service -Name sshd" : "Stop-Service -Name sshd -Force")
        : "$ProgressPreference = 'SilentlyContinue'\n" +
          "Stop-Service -Name sshd -Force -ErrorAction SilentlyContinue\n" +
          "$c = Get-WindowsCapability -Online -Name 'OpenSSH.Server*' | Select-Object -First 1\n" +
          "Remove-WindowsCapability -Online -Name $c.Name | Out-Null\n" +
          $"Remove-NetFirewallRule -Name {Shell.PsQuote(FirewallRule)} -ErrorAction SilentlyContinue";

    public sealed record SshState(bool Installed, string StartType, bool Running)
    {
        public string Serialize() => $"{(Installed ? "Installed" : "NotPresent")}|{StartType}|{(Running ? "Running" : "Stopped")}";
    }

    /// <summary>"Installed|Automatic|Running" (estado do recurso | inicialização | situação do sshd).</summary>
    public static SshState? Parse(string output)
    {
        var line = output.Replace("\0", string.Empty).Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Count(c => c == '|') == 2);
        if (line is null) return null;
        var p = line.Split('|');
        if (p[0].Length == 0) return null;
        bool installed = p[0].Equals("Installed", StringComparison.OrdinalIgnoreCase);
        string start = p[1] is "Automatic" or "Manual" or "Disabled" or "AutomaticDelayedStart" ? p[1] : "Manual";
        return new SshState(installed, start, p[2].Equals("Running", StringComparison.OrdinalIgnoreCase));
    }

    private readonly TweakContext _ctx;
    private readonly CachedRead _state;

    public SshServerTweak(TweakContext ctx)
    {
        _ctx = ctx;
        _state = new CachedRead(() =>
        {
            var r = _ctx.Shell.RunPowerShellAsync(ReadScript, TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
            return r.Success ? Parse(r.StdOut)?.Serialize() : null;
        });
    }

    private SshState? State => _state.Value is { } s ? Parse(s) : null;

    public string Id => "risco.ssh-server";
    public string Name => "Servidor SSH (OpenSSH)";
    public string Description =>
        "Instala o servidor OpenSSH do Windows e deixa o serviço sshd ligado, para acessar este PC pela rede com ssh.";
    public TweakCategory Category => TweakCategory.Windows;
    public TweakRisk Risk => TweakRisk.High;
    public int Points => 0;
    public bool InBoost => false;
    public string? Notice =>
        "Abre a porta 22 no firewall para a rede. Use senha forte ou, melhor, só chave: em C:\\ProgramData\\ssh\\sshd_config, PasswordAuthentication no.";

    public bool IsApplicable() => State is not null;

    public bool IsApplied() => State is { Installed: true, StartType: "Automatic", Running: true };

    public async Task ApplyAsync()
    {
        var before = State ?? throw new InvalidOperationException("Não foi possível ler o recurso OpenSSH do Windows.");
        var r = await _ctx.Shell.RunPowerShellMutatingAsync($"{Name}: instalar e ligar o sshd", ApplyScript, TimeSpan.FromMinutes(15)).ConfigureAwait(false);
        _state.Invalidate();
        if (!r.Success) throw new InvalidOperationException($"Falha ao instalar ou ligar o OpenSSH: {r.StdErr}".Trim());
        if (!r.Simulated) _ctx.SaveCustomBackup(Id, BackupKey, before.Serialize(), $"OpenSSH estava: {before.Serialize()}");
    }

    public async Task RevertAsync()
    {
        var saved = _ctx.Backup.ForTweak(Id).FirstOrDefault(b => b.CustomKey == BackupKey)?.CustomValue;
        var before = (saved is null ? null : Parse(saved)) ?? new SshState(false, "Manual", false);
        var r = await _ctx.Shell.RunPowerShellMutatingAsync($"Desfazer {Name}", RevertScript(before), TimeSpan.FromMinutes(15)).ConfigureAwait(false);
        _state.Invalidate();
        if (!r.Success) throw new InvalidOperationException($"Falha ao desfazer o OpenSSH: {r.StdErr}".Trim());
        if (!_ctx.DryRun) _ctx.Backup.RemoveTweak(Id);
    }
}

/// <summary>
/// Remove o Edge pelo desinstalador do próprio Edge. O estado vem da entrada de desinstalação do Edge no registro.
/// O WebView2 Runtime não é tocado (Widgets, Ajuda e muitos apps dependem dele).
/// </summary>
public sealed class EdgeRemoveTweak(TweakContext ctx) : ITweak
{
    public const string UninstallKey = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Microsoft Edge";
    public const string EdgeUpdateDev = @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdateDev";
    public static readonly string[] UninstallArgs = ["--uninstall", "--system-level", "--force-uninstall", "--verbose-logging"];
    public static readonly string[] ReinstallArgs =
        ["install", "--id", "Microsoft.Edge", "--exact", "--silent", "--accept-source-agreements", "--accept-package-agreements"];

    public string Id => "risco.edge-remove";
    public string Name => "Remover o Microsoft Edge";
    public string Description =>
        "Desinstala o navegador Edge com o desinstalador do próprio Edge. O WebView2, usado por Widgets, Ajuda e outros apps, continua instalado.";
    public TweakCategory Category => TweakCategory.Windows;
    public TweakRisk Risk => TweakRisk.High;
    public int Points => 0;
    public bool InBoost => false;
    public string? Notice =>
        "Fora da Europa o Windows pode recusar a remoção; o app avisa se isso acontecer. Desfazer reinstala o Edge pelo winget, mas favoritos e senhas só voltam se estiverem sincronizados na conta Microsoft. Links que exigem o Edge podem parar de abrir.";

    public string? Version => ctx.Registry.Read(RegHive.LocalMachine, UninstallKey, "DisplayVersion")?.Text is { Length: > 0 } v ? v : null;

    public string? InstallLocation => ctx.Registry.Read(RegHive.LocalMachine, UninstallKey, "InstallLocation")?.Text;

    public static string SetupPath(string installLocation, string version) =>
        System.IO.Path.Combine(installLocation, version, "Installer", "setup.exe");

    public bool IsApplicable() => true;

    public bool IsApplied() => Version is null;

    public async Task ApplyAsync()
    {
        if (Version is not { } version || InstallLocation is not { Length: > 0 } location) return;
        // Liberação de desinstalação do próprio EdgeUpdate (guardada para o desfazer).
        ctx.Registry.Set(Id, RegHive.LocalMachine, EdgeUpdateDev, "AllowUninstall", RegistryValueData.String(string.Empty));
        var r = await ctx.Shell.RunMutatingAsync($"{Name}: setup.exe {string.Join(' ', UninstallArgs)}",
            SetupPath(location, version), UninstallArgs, TimeSpan.FromMinutes(10)).ConfigureAwait(false);
        if (r.Simulated) return;
        if (Version is not null)
        {
            ctx.Registry.Restore(Id);
            throw new InvalidOperationException(
                $"O Windows recusou remover o Edge (código {r.ExitCode}). Isso é comum fora do Espaço Econômico Europeu; nada foi mudado.");
        }
    }

    public async Task RevertAsync()
    {
        if (Version is null)
        {
            var r = await ctx.Shell.RunMutatingAsync($"Desfazer {Name}: winget {string.Join(' ', ReinstallArgs)}",
                "winget.exe", ReinstallArgs, TimeSpan.FromMinutes(15)).ConfigureAwait(false);
            if (!r.Success) throw new InvalidOperationException($"O winget não conseguiu reinstalar o Edge (código {r.ExitCode}).");
        }
        ctx.Registry.Restore(Id);
        if (!ctx.DryRun) ctx.Backup.RemoveTweak(Id);
    }
}

/// <summary>
/// Desliga o BitLocker do disco do Windows (descriptografa) e impede o Windows de criptografar sozinho de novo
/// (PreventDeviceEncryption). Desfazer volta o valor do registro e, se o disco estava criptografado, liga o BitLocker
/// de novo com uma chave de recuperação NOVA.
/// </summary>
public sealed class BitLockerOffTweak : ITweak
{
    public const string BackupKey = "volume-status";
    public const string PolicyKey = @"SYSTEM\CurrentControlSet\Control\BitLocker";

    public const string ReadScript =
        "$v = Get-BitLockerVolume -MountPoint $env:SystemDrive -ErrorAction SilentlyContinue\n" +
        "if ($v) { [string]$v.VolumeStatus }";

    public const string DisableScript =
        "$ProgressPreference = 'SilentlyContinue'\n" +
        "Disable-BitLocker -MountPoint $env:SystemDrive | Out-Null";

    public const string EnableScript =
        "$ProgressPreference = 'SilentlyContinue'\n" +
        "$d = $env:SystemDrive\n" +
        "Enable-BitLocker -MountPoint $d -UsedSpaceOnly -TpmProtector | Out-Null\n" +
        "Add-BitLockerKeyProtector -MountPoint $d -RecoveryPasswordProtector | Out-Null";

    public static bool IsEncrypted(string? status) =>
        status is "FullyEncrypted" or "EncryptionInProgress" or "EncryptionPaused";

    private readonly TweakContext _ctx;
    private readonly CachedRead _status;

    public BitLockerOffTweak(TweakContext ctx)
    {
        _ctx = ctx;
        _status = new CachedRead(() =>
        {
            var r = _ctx.Shell.RunPowerShellAsync(ReadScript, TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
            var s = r.Success ? r.StdOut.Trim() : string.Empty;
            return s.Length == 0 ? null : s;
        });
    }

    public string Id => "risco.bitlocker-off";
    public string Name => "Desligar o BitLocker do disco do Windows";
    public string Description =>
        "Descriptografa o disco do Windows e impede que o Windows criptografe o disco sozinho de novo.";
    public TweakCategory Category => TweakCategory.Windows;
    public TweakRisk Risk => TweakRisk.High;
    public int Points => 0;
    public bool InBoost => false;
    public string? Notice =>
        "Sem criptografia, quem tirar o disco do PC lê todos os arquivos. A descriptografia leva horas: dá para usar o PC, mas não desligue da tomada. Desfazer liga o BitLocker de novo com uma chave de recuperação nova; guarde a chave nova.";

    public string? Status => _status.Value;

    public bool IsApplicable() => true;

    public bool IsApplied() =>
        !IsEncrypted(Status) && _ctx.Registry.Read(RegHive.LocalMachine, PolicyKey, "PreventDeviceEncryption")?.Number == 1;

    public async Task ApplyAsync()
    {
        var before = Status ?? "FullyDecrypted";
        _ctx.Registry.Set(Id, RegHive.LocalMachine, PolicyKey, "PreventDeviceEncryption", RegistryValueData.DWord(1));
        if (IsEncrypted(before))
        {
            var r = await _ctx.Shell.RunPowerShellMutatingAsync($"{Name}: Disable-BitLocker", DisableScript, TimeSpan.FromMinutes(5)).ConfigureAwait(false);
            _status.Invalidate();
            if (!r.Success) throw new InvalidOperationException($"Falha ao desligar o BitLocker: {r.StdErr}".Trim());
        }
        _ctx.SaveCustomBackup(Id, BackupKey, before, $"BitLocker estava: {before}");
    }

    public async Task RevertAsync()
    {
        var before = _ctx.Backup.ForTweak(Id).FirstOrDefault(b => b.CustomKey == BackupKey)?.CustomValue;
        _ctx.Registry.Restore(Id);
        if (IsEncrypted(before) && !IsEncrypted(Status))
        {
            var r = await _ctx.Shell.RunPowerShellMutatingAsync($"Desfazer {Name}: Enable-BitLocker", EnableScript, TimeSpan.FromMinutes(5)).ConfigureAwait(false);
            _status.Invalidate();
            if (!r.Success)
                throw new InvalidOperationException($"Falha ao religar o BitLocker (espere a descriptografia terminar e tente de novo): {r.StdErr}".Trim());
        }
        if (!_ctx.DryRun) _ctx.Backup.RemoveTweak(Id);
    }
}
