using System.IO;
using System.Text;
using GueibsOptimizer.Core;
using GueibsOptimizer.Tests.Fakes;
using Microsoft.Win32;

namespace GueibsOptimizer.Tests.Bateria;

/// <summary>
/// Ciclo REAL no registro do Windows (não em memória) para os ajustes que só gravam em HKCU: cada caminho que o ajuste
/// toca é desviado para uma subchave de teste em HKCU\Software\GueibsOptimizerTestes\&lt;guid&gt;, apagada no fim.
/// Prova com o registro de verdade que Aplicar → IsApplied → Desfazer devolve o estado exato, inclusive quando a chave
/// ou o valor não existia (o Desfazer tem que apagar o que criou). Nada fora da subchave de teste é tocado.
/// </summary>
public class ContratoHkcuRealTests
{
    private const int Build = 22631;
    private const string TestRoot = @"Software\GueibsOptimizerTestes";

    /// <summary>Ajustes aplicáveis que, no Windows em memória, só escrevem em HKCU e não chamam processo nem tarefa.</summary>
    public static TheoryData<string> AjustesSoHkcu()
    {
        var data = new TheoryData<string>();
        using var sim = OsInfo.Simulate(Build);
        foreach (var id in ProbeIds())
        {
            using var sys = new FakeSystem();
            var t = sys.Tweaks.Find(id)!;
            if (!t.IsApplicable()) continue;
            string tasksBefore = sys.Tasks.Snapshot();
            sys.Processes.Calls.Clear();
            t.ApplyAsync().GetAwaiter().GetResult();
            if (sys.Registry.Writes.Count > 0 && sys.Processes.Calls.Count == 0 && sys.Tasks.Snapshot() == tasksBefore &&
                sys.Registry.Writes.All(w => w.Hive == RegHive.CurrentUser))
                data.Add(id);
        }
        return data;
    }

    private static List<string> ProbeIds()
    {
        using var sys = new FakeSystem();
        return sys.Tweaks.All.Select(t => t.Id).ToList();
    }

    [Fact]
    public void HaAjustesSuficientesParaOCicloReal()
    {
        int count = AjustesSoHkcu().Cast<object>().Count();
        Assert.True(count >= 10, $"só {count} ajustes só-HKCU");
    }

    [Theory]
    [MemberData(nameof(AjustesSoHkcu))]
    public async Task NadaExistia_DesfazerApagaTudoQueCriou(string id)
    {
        using var sim = OsInfo.Simulate(Build);
        using var real = new RedirectedHkcu();
        var (tweak, _) = real.Build(id);

        Assert.False(tweak.IsApplied(), $"{id} aparece aplicado com a subchave vazia");
        await tweak.ApplyAsync();
        Assert.True(tweak.IsApplied(), $"{id}: IsApplied falso depois de aplicar no registro real");
        Assert.NotEqual(string.Empty, real.Dump());

        await tweak.RevertAsync();
        Assert.False(tweak.IsApplied(), $"{id}: continua aplicado depois de desfazer");
        Assert.True(string.IsNullOrEmpty(real.Dump()), $"{id}: sobrou no registro depois de desfazer:\n{real.Dump()}");
    }

    [Theory]
    [MemberData(nameof(AjustesSoHkcu))]
    public async Task JaExistia_DesfazerDevolveValorETipoExatos(string id)
    {
        using var sim = OsInfo.Simulate(Build);

        // Onde o ajuste escreve e com que tipo (descoberto no Windows em memória).
        List<InMemoryRegistry.Write> writes;
        using (var probe = new FakeSystem())
        {
            await probe.Tweaks.Find(id)!.ApplyAsync();
            writes = probe.Registry.Writes.Where(w => w.Value is not null)
                .GroupBy(w => w.Location, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        }

        using var real = new RedirectedHkcu();
        var (tweak, backend) = real.Build(id);
        foreach (var w in writes)
            backend.SetValue(w.Hive, w.KeyPath, w.ValueName, Different(w.Value!));
        string before = real.Dump();

        await tweak.ApplyAsync();
        Assert.NotEqual(before, real.Dump());
        await tweak.RevertAsync();
        Assert.Equal(before, real.Dump());
    }

    /// <summary>Valor do mesmo tipo e conteúdo diferente do que o ajuste grava.</summary>
    private static RegistryValueData Different(RegistryValueData v) => v.Kind switch
    {
        RegistryValueKind.DWord => RegistryValueData.DWord((uint)((v.Number ?? 0) + 7)),
        RegistryValueKind.QWord => v with { Number = (v.Number ?? 0) + 7 },
        RegistryValueKind.MultiString => v with { Lines = ["valor-antigo"] },
        RegistryValueKind.Binary => v with { Base64 = Convert.ToBase64String([9, 9, 9]) },
        _ => v with { Text = "valor-antigo" },
    };

    /// <summary>Subchave de teste no registro real e um backend que desvia todos os caminhos para dentro dela.</summary>
    private sealed class RedirectedHkcu : IDisposable
    {
        private readonly string _root = $@"{TestRoot}\{Guid.NewGuid():N}";
        private readonly string _backupFile = Path.Combine(Path.GetTempPath(), $"gueibs-hkcu-{Guid.NewGuid():N}.json");

        public RedirectedHkcu()
        {
            // As raízes desviadas (HKCU e HKLM) existem sempre, como no Windows; só o que fica abaixo delas conta.
            using var cu = Registry.CurrentUser.CreateSubKey($@"{_root}\HKCU");
            using var lm = Registry.CurrentUser.CreateSubKey($@"{_root}\HKLM");
        }

        public (Models.ITweak Tweak, IRegistryBackend Backend) Build(string id)
        {
            var backend = new Redirect(_root);
            var ctx = new TweakContext(new Logger(null), new BackupStore(_backupFile), false, backend,
                new NoProcesses(), new FakeTaskScheduler());
            return (Services.TweakRegistry.CreateDefault(ctx).Find(id)!, backend);
        }

        /// <summary>Todos os valores (com tipo) e subchaves sob a subchave de teste, lidos do registro real.</summary>
        public string Dump()
        {
            var sb = new StringBuilder();
            foreach (var hive in new[] { "HKCU", "HKLM" })
            {
                using var k = Registry.CurrentUser.OpenSubKey($@"{_root}\{hive}");
                if (k is null) sb.AppendLine($"(raiz {hive} apagada)");
                else Walk(k, hive, sb);
            }
            return sb.ToString();
        }

        private static void Walk(RegistryKey key, string path, StringBuilder sb)
        {
            foreach (var name in key.GetValueNames().Order(StringComparer.OrdinalIgnoreCase))
            {
                var kind = key.GetValueKind(name);
                var data = RegistryValueData.FromObject(key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)!, kind);
                sb.Append(path).Append('\\').Append(name).Append(" = ").Append(kind).Append(':').AppendLine(data.Display());
            }
            foreach (var sub in key.GetSubKeyNames().Order(StringComparer.OrdinalIgnoreCase))
            {
                sb.Append(path).Append('\\').AppendLine(sub);
                using var child = key.OpenSubKey(sub)!;
                Walk(child, path + "\\" + sub, sb);
            }
        }

        public void Dispose()
        {
            Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);
            using (var parent = Registry.CurrentUser.OpenSubKey(TestRoot))
                if (parent is { SubKeyCount: 0, ValueCount: 0 })
                    Registry.CurrentUser.DeleteSubKey(TestRoot, throwOnMissingSubKey: false);
            try { File.Delete(_backupFile); } catch (IOException) { }
        }
    }

    /// <summary>Registro real, mas sempre dentro da subchave de teste em HKCU.</summary>
    private sealed class Redirect(string root) : IRegistryBackend
    {
        private static readonly WindowsRegistryBackend Real = WindowsRegistryBackend.Instance;
        private string Map(RegHive hive, string keyPath) => $@"{root}\{RegistryTweak.HiveName(hive)}\{keyPath}";

        public bool KeyExists(RegHive hive, string keyPath) => Real.KeyExists(RegHive.CurrentUser, Map(hive, keyPath));
        public RegistryValueData? GetValue(RegHive hive, string keyPath, string valueName) => Real.GetValue(RegHive.CurrentUser, Map(hive, keyPath), valueName);
        public void SetValue(RegHive hive, string keyPath, string valueName, RegistryValueData value) => Real.SetValue(RegHive.CurrentUser, Map(hive, keyPath), valueName, value);
        public void DeleteValue(RegHive hive, string keyPath, string valueName) => Real.DeleteValue(RegHive.CurrentUser, Map(hive, keyPath), valueName);
        public bool IsKeyEmpty(RegHive hive, string keyPath) => Real.IsKeyEmpty(RegHive.CurrentUser, Map(hive, keyPath));
        public void DeleteEmptyKey(RegHive hive, string keyPath) => Real.DeleteEmptyKey(RegHive.CurrentUser, Map(hive, keyPath));
    }

    /// <summary>Estes ajustes não chamam processos; se algum chamar, o teste falha em vez de rodar algo no Windows.</summary>
    private sealed class NoProcesses : IProcessRunner
    {
        public Task<ShellResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, Encoding? outputEncoding, CancellationToken ct) =>
            throw new InvalidOperationException($"processo inesperado num ajuste só de registro: {fileName} {string.Join(' ', arguments)}");
    }
}
