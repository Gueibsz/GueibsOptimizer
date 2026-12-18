using System.Diagnostics;
using GueibsOptimizer.Core;
using System.IO;
using Microsoft.Win32;

namespace GueibsOptimizer.Services;

public sealed record RestorePointResult(bool Success, string Message, bool Simulated = false);

public interface IRestorePointService
{
    Task<RestorePointResult> CreateAsync(string description, CancellationToken ct = default);
}

/// <summary>
/// Cria ponto de restauração com Checkpoint-Computer. Se a Proteção do Sistema estiver desligada,
/// tenta habilitar com Enable-ComputerRestore antes.
/// </summary>
public sealed class RestorePointService(Shell shell, Logger logger) : IRestorePointService
{
    public async Task<RestorePointResult> CreateAsync(string description, CancellationToken ct = default)
    {
        string script = $$"""
            $ErrorActionPreference = 'Stop'
            try { Enable-ComputerRestore -Drive "$env:SystemDrive\" } catch { Write-Output ("ENABLE_FAIL: " + $_.Exception.Message) }
            try {
                $w = $null
                Checkpoint-Computer -Description {{Shell.PsQuote(description)}} -RestorePointType 'MODIFY_SETTINGS' -WarningVariable w -WarningAction SilentlyContinue
                if ($w) { Write-Output ("WARN: " + ($w -join ' ')) } else { Write-Output 'OK' }
            } catch {
                Write-Output ("FAIL: " + $_.Exception.Message)
                exit 1
            }
            """;

        // 16.5: o Windows recusa um segundo ponto em 24 h; o limite é zerado só durante a criação e volta ao valor exato de antes.
        ShellResult result;
        using (shell.DryRun ? null : RestoreFrequencyOverride.Begin(Registry.LocalMachine, RestoreFrequencyOverride.KeyPath, logger))
            result = await shell.RunPowerShellMutatingAsync("Criar ponto de restauração", script,
                TimeSpan.FromMinutes(5), ct).ConfigureAwait(false);

        if (result.Simulated)
            return new RestorePointResult(true, "Ponto de restauração simulado (modo simulação).", Simulated: true);

        var output = result.StdOut.Trim();
        if (result.Success && output.Contains("OK", StringComparison.Ordinal) && !output.Contains("WARN:", StringComparison.Ordinal))
        {
            logger.Info($"Ponto de restauração criado: {description}");
            return new RestorePointResult(true, "Ponto de restauração criado.");
        }

        string reason;
        if (output.Contains("WARN:", StringComparison.Ordinal))
            reason = "O Windows recusou criar um novo ponto agora. Tente de novo em alguns minutos.";
        else if (result.TimedOut)
            reason = "A criação do ponto de restauração demorou demais.";
        else
            reason = "Não foi possível criar o ponto de restauração. Verifique se a Proteção do Sistema está ativa.";

        logger.Warn($"{reason} Detalhes: {output} {result.StdErr.Trim()}");
        return new RestorePointResult(false, reason);
    }

    /// <summary>Abre o Restaurar Sistema do Windows.</summary>
    public static bool OpenSystemRestore(Logger logger)
    {
        try
        {
            Process.Start(new ProcessStartInfo("rstrui.exe") { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex)
        {
            logger.Error("Não foi possível abrir o Restaurar Sistema", ex);
            return false;
        }
    }
}

/// <summary>
/// Ponto de restauração opcional (Configurações > "Criar ponto de restauração antes de mudanças").
/// Desligado, devolve "pulado" com sucesso, e o fluxo segue sem perguntar.
/// </summary>
public sealed class OptionalRestorePointService(IRestorePointService inner, Func<bool> enabled, Logger logger) : IRestorePointService
{
    public const string SkippedMessage = "Ponto de restauração não criado: a opção está desligada em Configurações.";

    public Task<RestorePointResult> CreateAsync(string description, CancellationToken ct = default)
    {
        if (enabled()) return inner.CreateAsync(description, ct);
        logger.Info($"{SkippedMessage} ({description})");
        return Task.FromResult(new RestorePointResult(true, SkippedMessage));
    }
}

/// <summary>
/// 16.5: zera SystemRestorePointCreationFrequency enquanto o ponto é criado (o padrão do Windows é um ponto a cada
/// 24 h) e, no Dispose, devolve o valor exato de antes com o tipo, ou apaga o valor se ele não existia.
/// Já em 0, ou sem acesso à chave, não mexe em nada.
/// </summary>
public sealed class RestoreFrequencyOverride : IDisposable
{
    public const string KeyPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
    public const string ValueName = "SystemRestorePointCreationFrequency";

    private readonly RegistryKey? _key;
    private readonly object? _old;
    private readonly RegistryValueKind _kind;

    private RestoreFrequencyOverride(RegistryKey? key, object? old, RegistryValueKind kind)
    {
        _key = key;
        _old = old;
        _kind = kind;
    }

    /// <summary>True quando o valor foi trocado e será devolvido no Dispose.</summary>
    public bool Active => _key is not null;

    public static RestoreFrequencyOverride Begin(RegistryKey root, string path, Logger? logger)
    {
        RegistryKey? key = null;
        try
        {
            key = root.OpenSubKey(path, writable: true);
            if (key is null) return new(null, null, RegistryValueKind.Unknown);
            var old = key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            var kind = old is null ? RegistryValueKind.Unknown : key.GetValueKind(ValueName);
            if (old is int n && n == 0 && kind == RegistryValueKind.DWord)
            {
                key.Dispose();
                return new(null, null, RegistryValueKind.Unknown);
            }
            key.SetValue(ValueName, 0, RegistryValueKind.DWord);
            return new(key, old, kind);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            key?.Dispose();
            logger?.Warn($"Ponto de restauração: não foi possível suspender o limite de 24 h ({ex.Message}).");
            return new(null, null, RegistryValueKind.Unknown);
        }
    }

    public void Dispose()
    {
        if (_key is null) return;
        try
        {
            if (_old is null) _key.DeleteValue(ValueName, throwOnMissingValue: false);
            else _key.SetValue(ValueName, _old, _kind);
        }
        finally { _key.Dispose(); }
    }
}
