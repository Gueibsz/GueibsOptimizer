using System.IO;
using System.Text.Json;
using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services.Tweaks;
using Microsoft.Win32;

namespace GueibsOptimizer.Services;

/// <summary>Um valor de usuário (HKCU) a copiar para o perfil padrão.</summary>
public sealed record ProfileValue(string TweakId, string KeyPath, string Name, RegistryValueData Value);

/// <summary>Como estava no perfil padrão antes da cópia (para o Desfazer devolver exatamente).</summary>
public sealed class DefaultProfileBackupEntry
{
    public string KeyPath { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool Existed { get; set; }
    public RegistryValueData? Previous { get; set; }

    /// <summary>Primeira chave que não existia (apagada no Desfazer se ficar vazia).</summary>
    public string? CreatedKeyPath { get; set; }
}

/// <summary>
/// Formatação para novos usuários: copia para o perfil padrão do Windows (C:\Users\Default\NTUSER.DAT, de onde nascem
/// as contas criadas depois) os valores de usuário (HKCU) dos ajustes que estão aplicados agora, exatamente como estão.
/// Contas que já existem não mudam. O estado anterior de cada valor fica em default-profile-backup.json e o Desfazer
/// devolve o valor e o tipo de antes, ou apaga o que não existia.
/// </summary>
public sealed class DefaultProfileService(Logger logger, bool dryRun, string? backupPath = null)
{
    public string BackupPath { get; } = backupPath ?? Path.Combine(AppPaths.DataDirectory, "default-profile-backup.json");

    public bool HasBackup => File.Exists(BackupPath);

    /// <summary>Valores HKCU dos ajustes aplicados, lidos do usuário atual (o que está valendo agora).</summary>
    public static List<ProfileValue> Plan(IEnumerable<ITweak> tweaks, Func<string, string, RegistryValueData?> readCurrentUser)
    {
        var result = new List<ProfileValue>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tweaks)
        {
            bool applied;
            try { applied = t.IsApplicable() && t.IsApplied(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { applied = false; }
            if (!applied) continue;
            foreach (var (key, name) in UserLocations(t))
            {
                // Valor ausente (ajuste que vale pela falta do valor) não tem o que copiar.
                if (readCurrentUser(key, name) is not { } value || !seen.Add(key + "\\" + name)) continue;
                result.Add(new ProfileValue(t.Id, key, name, value));
            }
        }
        return result;
    }

    private static IEnumerable<(string Key, string Name)> UserLocations(ITweak t)
    {
        if (t is RegistrySettingsTweak rs)
            foreach (var s in rs.RegistryLocations.Where(s => s.Hive == RegHive.CurrentUser)) yield return (s.KeyPath, s.ValueName);
        if (t is DeclarativeTweak d)
            foreach (var r in d.Definition.Registry.Where(r => r.Hive == "HKCU")) yield return (r.Path, r.Name);
    }

    /// <summary>Grava os valores em <paramref name="root"/> (a raiz do perfil padrão carregado), guardando o estado anterior.</summary>
    public int Copy(IReadOnlyList<ProfileValue> values, RegistryKey root)
    {
        if (dryRun)
        {
            foreach (var v in values) logger.Simulated($"Perfil padrão: {v.KeyPath}\\{v.Name} seria definido como {v.Value.Display()}");
            return 0;
        }
        var backup = LoadBackup();
        int written = 0;
        foreach (var v in values)
        {
            var current = Read(root, v.KeyPath, v.Name);
            if (v.Value.SameValueAs(current)) continue;
            // Se já houve uma cópia antes, o estado original continua sendo o da primeira vez.
            if (!backup.Any(b => Same(b, v.KeyPath, v.Name)))
                backup.Add(new DefaultProfileBackupEntry
                {
                    KeyPath = v.KeyPath, Name = v.Name, Existed = current is not null, Previous = current,
                    CreatedKeyPath = FirstMissingKey(root, v.KeyPath)
                });
            SaveBackup(backup); // antes de escrever: se cair no meio, o Desfazer ainda sabe o que voltar
            using var key = root.CreateSubKey(v.KeyPath, writable: true) ?? throw new IOException($"Não foi possível abrir {v.KeyPath}.");
            key.SetValue(v.Name, v.Value.ToRegistryObject(), v.Value.Kind);
            written++;
        }
        logger.Info($"Perfil padrão: {written} valor(es) copiado(s) para novos usuários.");
        return written;
    }

    /// <summary>Devolve o perfil padrão ao estado de antes da primeira cópia e apaga o backup.</summary>
    public int Undo(RegistryKey root)
    {
        var backup = LoadBackup();
        if (dryRun)
        {
            foreach (var b in backup) logger.Simulated($"Perfil padrão: {b.KeyPath}\\{b.Name} voltaria ao valor de antes");
            return 0;
        }
        int restored = 0;
        foreach (var b in Enumerable.Reverse(backup))
        {
            using (var key = root.OpenSubKey(b.KeyPath, writable: true))
            {
                if (b.Existed && b.Previous is { } prev) (key ?? root.CreateSubKey(b.KeyPath, true))!.SetValue(b.Name, prev.ToRegistryObject(), prev.Kind);
                else key?.DeleteValue(b.Name, throwOnMissingValue: false);
            }
            if (!b.Existed && b.CreatedKeyPath is { } created) DeleteIfEmpty(root, b.KeyPath, created);
            restored++;
        }
        File.Delete(BackupPath);
        logger.Info($"Perfil padrão: {restored} valor(es) voltaram ao estado de antes.");
        return restored;
    }

    private static bool Same(DefaultProfileBackupEntry b, string key, string name) =>
        string.Equals(b.KeyPath, key, StringComparison.OrdinalIgnoreCase) && string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase);

    public static RegistryValueData? Read(RegistryKey root, string keyPath, string name)
    {
        using var key = root.OpenSubKey(keyPath);
        var raw = key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return raw is null ? null : RegistryValueData.FromObject(raw, key!.GetValueKind(name));
    }

    private static string? FirstMissingKey(RegistryKey root, string keyPath)
    {
        var parts = keyPath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 1; i <= parts.Length; i++)
        {
            var path = string.Join('\\', parts.Take(i));
            using var k = root.OpenSubKey(path);
            if (k is null) return path;
        }
        return null;
    }

    /// <summary>Apaga, de baixo para cima, as chaves vazias criadas pela cópia (até a primeira que não existia).</summary>
    private static void DeleteIfEmpty(RegistryKey root, string keyPath, string createdKeyPath)
    {
        var path = keyPath;
        while (path.Length >= createdKeyPath.Length)
        {
            using (var k = root.OpenSubKey(path))
                if (k is null || k.SubKeyCount > 0 || k.ValueCount > 0) return;
            root.DeleteSubKey(path, throwOnMissingSubKey: false);
            if (string.Equals(path, createdKeyPath, StringComparison.OrdinalIgnoreCase)) return;
            int cut = path.LastIndexOf('\\');
            if (cut <= 0) return;
            path = path[..cut];
        }
    }

    private List<DefaultProfileBackupEntry> LoadBackup()
    {
        try { return File.Exists(BackupPath) ? JsonSerializer.Deserialize<List<DefaultProfileBackupEntry>>(File.ReadAllText(BackupPath)) ?? [] : []; }
        catch (JsonException) { throw new InvalidDataException($"O backup do perfil padrão está corrompido: {BackupPath}"); }
    }

    private void SaveBackup(List<DefaultProfileBackupEntry> backup)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(BackupPath)!);
        File.WriteAllText(BackupPath, JsonSerializer.Serialize(backup, new JsonSerializerOptions { WriteIndented = true }));
    }
}

/// <summary>Carrega o NTUSER.DAT do perfil padrão em HKEY_USERS (reg.exe load) e descarrega no fim.</summary>
public sealed class DefaultUserHive : IAsyncDisposable
{
    public const string MountName = "GueibsOptimizerDefault";

    private readonly Shell _shell;
    private bool _loaded;

    private DefaultUserHive(Shell shell) => _shell = shell;

    public RegistryKey Root { get; private set; } = null!;

    /// <summary>Caminho do NTUSER.DAT do perfil padrão (ProfileList\Default; normalmente C:\Users\Default).</summary>
    public static string HivePath()
    {
        using var list = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
        var dir = list?.GetValue("Default") as string ?? @"%SystemDrive%\Users\Default";
        return Path.Combine(Environment.ExpandEnvironmentVariables(dir), "NTUSER.DAT");
    }

    public static async Task<DefaultUserHive> MountAsync(Shell shell)
    {
        var hive = new DefaultUserHive(shell);
        string path = HivePath();
        if (!File.Exists(path)) throw new FileNotFoundException("Perfil padrão do Windows não encontrado.", path);
        // Sobra de uma vez interrompida (app fechado no meio): descarrega antes.
        if (Registry.Users.OpenSubKey(MountName) is { } left)
        {
            left.Dispose();
            await shell.RunAsync("reg.exe", ["unload", $@"HKU\{MountName}"]).ConfigureAwait(false);
        }
        var r = await shell.RunAsync("reg.exe", ["load", $@"HKU\{MountName}", path]).ConfigureAwait(false);
        if (!r.Success) throw new IOException($"Não foi possível carregar o perfil padrão: {r.StdErr.Trim()}{r.StdOut.Trim()}");
        hive._loaded = true;
        hive.Root = Registry.Users.OpenSubKey(MountName, writable: true) ?? throw new IOException("Perfil padrão carregado, mas não abriu.");
        return hive;
    }

    public async ValueTask DisposeAsync()
    {
        Root?.Dispose();
        if (!_loaded) return;
        // As alças do registro precisam estar fechadas antes do unload.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var r = await _shell.RunAsync("reg.exe", ["unload", $@"HKU\{MountName}"]).ConfigureAwait(false);
        _loaded = false;
        if (!r.Success) throw new IOException($"O perfil padrão não foi descarregado: {r.StdErr.Trim()}{r.StdOut.Trim()}");
    }
}
