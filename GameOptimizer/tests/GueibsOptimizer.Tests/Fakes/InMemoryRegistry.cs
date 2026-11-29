using GueibsOptimizer.Core;
using Microsoft.Win32;

namespace GueibsOptimizer.Tests.Fakes;

/// <summary>
/// Registro em memória (HKLM e HKCU) para os testes: nada chega ao Windows real. Guarda cada escrita para a guarda de
/// segurança e gera uma "foto" textual para comparar o estado antes e depois.
/// </summary>
public sealed class InMemoryRegistry : IRegistryBackend
{
    private readonly Dictionary<string, Dictionary<string, RegistryValueData>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public sealed record Write(RegHive Hive, string KeyPath, string ValueName, RegistryValueData? Value)
    {
        public string Location => $@"{RegistryTweak.HiveName(Hive)}\{KeyPath}\{ValueName}";
        public bool IsDelete => Value is null;
    }

    /// <summary>Todas as escritas e remoções de valor, na ordem.</summary>
    public List<Write> Writes { get; } = [];

    private static string Id(RegHive hive, string keyPath) => $@"{RegistryTweak.HiveName(hive)}\{keyPath.Trim('\\')}";

    private void CreateKey(RegHive hive, string keyPath)
    {
        var parts = keyPath.Trim('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 1; i <= parts.Length; i++)
        {
            var id = Id(hive, string.Join('\\', parts.Take(i)));
            if (!_keys.ContainsKey(id)) _keys[id] = new Dictionary<string, RegistryValueData>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public bool KeyExists(RegHive hive, string keyPath) => _keys.ContainsKey(Id(hive, keyPath));

    public RegistryValueData? GetValue(RegHive hive, string keyPath, string valueName) =>
        _keys.TryGetValue(Id(hive, keyPath), out var values) && values.TryGetValue(valueName, out var v) ? v : null;

    public void SetValue(RegHive hive, string keyPath, string valueName, RegistryValueData value)
    {
        CreateKey(hive, keyPath);
        _keys[Id(hive, keyPath)][valueName] = value;
        Writes.Add(new Write(hive, keyPath, valueName, value));
    }

    public void DeleteValue(RegHive hive, string keyPath, string valueName)
    {
        if (_keys.TryGetValue(Id(hive, keyPath), out var values) && values.Remove(valueName))
            Writes.Add(new Write(hive, keyPath, valueName, null));
    }

    public bool IsKeyEmpty(RegHive hive, string keyPath)
    {
        var id = Id(hive, keyPath);
        return _keys.TryGetValue(id, out var values) && values.Count == 0
               && !_keys.Keys.Any(k => k.StartsWith(id + "\\", StringComparison.OrdinalIgnoreCase));
    }

    public void DeleteEmptyKey(RegHive hive, string keyPath)
    {
        if (IsKeyEmpty(hive, keyPath)) _keys.Remove(Id(hive, keyPath));
    }

    /// <summary>Semeia um valor sem contar como escrita de um ajuste.</summary>
    public void Seed(RegHive hive, string keyPath, string valueName, RegistryValueData value)
    {
        CreateKey(hive, keyPath);
        _keys[Id(hive, keyPath)][valueName] = value;
    }

    public void SeedKey(RegHive hive, string keyPath) => CreateKey(hive, keyPath);

    /// <summary>Foto do registro inteiro: chaves (inclusive vazias) e valores com o tipo.</summary>
    public string Snapshot() => string.Join("\n", _keys.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).SelectMany(k =>
        new[] { $"[{k.Key}]" }.Concat(k.Value.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase)
            .Select(v => $"  {v.Key} ({v.Value.Kind}) = {v.Value.Display()}"))));

    /// <summary>Valor diferente do atual, do mesmo tipo (para testar que o desfazer devolve o valor anterior exato).</summary>
    public static RegistryValueData Sentinel(RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.DWord => RegistryValueData.DWord(48879),
        RegistryValueKind.QWord => RegistryValueData.FromObject(48879L, RegistryValueKind.QWord),
        RegistryValueKind.ExpandString => RegistryValueData.FromObject("%SystemRoot%\\sentinela", RegistryValueKind.ExpandString),
        RegistryValueKind.MultiString => RegistryValueData.FromObject(new[] { "sentinela" }, RegistryValueKind.MultiString),
        RegistryValueKind.Binary => RegistryValueData.FromObject(new byte[] { 0xBE, 0xEF }, RegistryValueKind.Binary),
        _ => RegistryValueData.String("sentinela")
    };
}
