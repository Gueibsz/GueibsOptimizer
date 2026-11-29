using System.Diagnostics;
using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests.Bateria;

/// <summary>
/// O exe de verdade com --dry-run --report não muda nada: lê (só leitura) cada valor de registro que algum ajuste
/// poderia tocar, roda o relatório e lê de novo. Precisa de administrador (o exe pede elevação), então fica fora da CI.
/// </summary>
[Trait("Category", "RequiresAdmin")]
[Trait("Category", "RequiresHKLM")]
public class DryRunRealTests
{
    private static string ExePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory); // ...\tests\GueibsOptimizer.Tests\bin\<cfg>\net8.0-windows\
        string config = dir.Parent!.Name;
        return Path.Combine(Regressao.Repo.Src(), "bin", config, "net8.0-windows", "GueibsOptimizer.exe");
    }

    /// <summary>Todos os locais de registro que os ajustes escrevem (descobertos aplicando tudo no Windows em memória).</summary>
    private static async Task<List<InMemoryRegistry.Write>> TouchedLocationsAsync()
    {
        var all = new List<InMemoryRegistry.Write>();
        foreach (var build in ContratoAjustesTests.Builds)
        {
            using var sim = OsInfo.Simulate(build);
            using var sys = new FakeSystem();
            foreach (var t in sys.Tweaks.All.Where(t => t.IsApplicable())) await t.ApplyAsync();
            all.AddRange(sys.Registry.Writes);
        }
        return all.GroupBy(w => w.Location, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }

    private static Dictionary<string, string> ReadReal(IEnumerable<InMemoryRegistry.Write> locations) =>
        locations.ToDictionary(w => w.Location, w =>
        {
            try { return WindowsRegistryBackend.Instance.GetValue(w.Hive, w.KeyPath, w.ValueName) is { } v ? $"{v.Kind}:{v.Display()}" : "(não existe)"; }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { return "(sem acesso)"; }
        }, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public async Task DryRunReportDoExeNaoAlteraORegistro()
    {
        var exe = ExePath();
        Assert.True(File.Exists(exe), $"exe não encontrado: {exe}");
        var locations = await TouchedLocationsAsync();
        Assert.True(locations.Count > 50, $"poucos locais ({locations.Count})");
        string backup = AppPaths.BackupFile;
        string? backupBefore = File.Exists(backup) ? File.ReadAllText(backup) : null;
        var before = ReadReal(locations);
        var started = DateTime.Now;

        using (var p = Process.Start(new ProcessStartInfo(exe) { ArgumentList = { "--dry-run", "--report" }, UseShellExecute = false, CreateNoWindow = true })!)
        {
            Assert.True(p.WaitForExit(TimeSpan.FromMinutes(5)), "o relatório passou de 5 minutos");
            Assert.Equal(0, p.ExitCode);
        }

        var after = ReadReal(locations);
        var changed = before.Where(kv => after[kv.Key] != kv.Value).Select(kv => $"{kv.Key}: {kv.Value} → {after[kv.Key]}").ToList();
        Assert.True(changed.Count == 0, "O --dry-run mudou o registro:\n" + string.Join("\n", changed));
        Assert.Equal(backupBefore, File.Exists(backup) ? File.ReadAllText(backup) : null);
        var report = new DirectoryInfo(AppPaths.LogDirectory).EnumerateFiles("simulacao-*.txt")
            .FirstOrDefault(f => f.LastWriteTime >= started.AddSeconds(-2));
        Assert.NotNull(report);
        Assert.Contains("simula", File.ReadAllText(report!.FullName), StringComparison.OrdinalIgnoreCase);
    }
}
