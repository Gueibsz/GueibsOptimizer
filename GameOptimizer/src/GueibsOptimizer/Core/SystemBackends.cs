using System.IO;
using System.Text;
using Microsoft.Win32;

namespace GueibsOptimizer.Core;

/// <summary>
/// Acesso cru ao registro. O app usa o registro real do Windows; os testes usam um registro em memória,
/// para que nenhum teste automatizado altere o Windows de verdade (protocolo de testes do CONTRIBUTING.md).
/// </summary>
public interface IRegistryBackend
{
    bool KeyExists(RegHive hive, string keyPath);

    /// <summary>Valor com o tipo; null se a chave ou o valor não existir.</summary>
    RegistryValueData? GetValue(RegHive hive, string keyPath, string valueName);

    /// <summary>Grava o valor, criando as chaves que faltarem.</summary>
    void SetValue(RegHive hive, string keyPath, string valueName, RegistryValueData value);

    void DeleteValue(RegHive hive, string keyPath, string valueName);

    /// <summary>A chave existe e não tem valores nem subchaves.</summary>
    bool IsKeyEmpty(RegHive hive, string keyPath);

    /// <summary>Apaga uma chave vazia (não recursivo).</summary>
    void DeleteEmptyKey(RegHive hive, string keyPath);
}

/// <summary>Registro real (visão de 64 bits).</summary>
public sealed class WindowsRegistryBackend : IRegistryBackend
{
    public static readonly WindowsRegistryBackend Instance = new();

    private static RegistryKey OpenBase(RegHive hive) => RegistryTweak.OpenBase(hive);

    public bool KeyExists(RegHive hive, string keyPath)
    {
        using var baseKey = OpenBase(hive);
        using var key = baseKey.OpenSubKey(keyPath, writable: false);
        return key is not null;
    }

    public RegistryValueData? GetValue(RegHive hive, string keyPath, string valueName)
    {
        using var baseKey = OpenBase(hive);
        using var key = baseKey.OpenSubKey(keyPath, writable: false);
        if (key is null) return null;
        var raw = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return raw is null ? null : RegistryValueData.FromObject(raw, key.GetValueKind(valueName));
    }

    public void SetValue(RegHive hive, string keyPath, string valueName, RegistryValueData value)
    {
        using var baseKey = OpenBase(hive);
        using var key = baseKey.CreateSubKey(keyPath, writable: true)
                        ?? throw new IOException($"Não foi possível abrir {RegistryTweak.HiveName(hive)}\\{keyPath}.");
        key.SetValue(valueName, value.ToRegistryObject(), value.Kind);
    }

    public void DeleteValue(RegHive hive, string keyPath, string valueName)
    {
        using var baseKey = OpenBase(hive);
        using var key = baseKey.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public bool IsKeyEmpty(RegHive hive, string keyPath)
    {
        using var baseKey = OpenBase(hive);
        using var key = baseKey.OpenSubKey(keyPath, writable: false);
        return key is { ValueCount: 0, SubKeyCount: 0 };
    }

    public void DeleteEmptyKey(RegHive hive, string keyPath)
    {
        using var baseKey = OpenBase(hive);
        baseKey.DeleteSubKey(keyPath, throwOnMissingSubKey: false);
    }
}

/// <summary>Executa um processo e devolve a saída. Nos testes é substituído por um simulador (powercfg, sc, PowerShell).</summary>
public interface IProcessRunner
{
    Task<ShellResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, Encoding? outputEncoding, CancellationToken ct);
}

/// <summary>Agendador de Tarefas usado pelos ajustes (habilitar/desabilitar tarefas existentes).</summary>
public interface ITaskSchedulerBackend
{
    /// <summary>true/false se a tarefa existe; null se não existe ou não pôde ser lida.</summary>
    bool? IsEnabled(string folderPath, string taskName);

    bool SetEnabled(string folderPath, string taskName, bool enabled);

    /// <summary>Como <see cref="SetEnabled"/>, mas diz por que falhou (tarefa sumiu ou o Windows negou o acesso).</summary>
    TaskWriteResult TrySetEnabled(string folderPath, string taskName, bool enabled) =>
        SetEnabled(folderPath, taskName, enabled) ? TaskWriteResult.Ok : TaskWriteResult.Failed;
}

/// <summary>Resultado de habilitar/desabilitar uma tarefa. AccessDenied = tarefa protegida pelo Windows (o app não tenta contornar).</summary>
public enum TaskWriteResult
{
    Ok,
    NotFound,
    AccessDenied,
    Failed
}

/// <summary>Agendador real (COM Schedule.Service).</summary>
public sealed class ComTaskSchedulerBackend : ITaskSchedulerBackend
{
    public static readonly ComTaskSchedulerBackend Instance = new();
    public bool? IsEnabled(string folderPath, string taskName) => TaskSchedulerCom.IsEnabled(folderPath, taskName);
    public bool SetEnabled(string folderPath, string taskName, bool enabled) => TaskSchedulerCom.SetEnabled(folderPath, taskName, enabled);
    public TaskWriteResult TrySetEnabled(string folderPath, string taskName, bool enabled) => TaskSchedulerCom.TrySetEnabled(folderPath, taskName, enabled);
}
